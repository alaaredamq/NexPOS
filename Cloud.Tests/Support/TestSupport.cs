using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Cloud.Data;
using Cloud.Services;
using Common.Licensing;
using Core.Entities.Products;
using Core.Entities.Users;
using Infrastructure.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Sync;
using Xunit;

namespace Cloud.Tests.Support;

public sealed class TestClock : TimeProvider
{
    public DateTimeOffset Now { get; set; } = new(2026, 11, 5, 12, 0, 0, TimeSpan.Zero);
    public override DateTimeOffset GetUtcNow() => Now;
}

/// <summary>Keeps the emails the cloud sends. <see cref="Fail"/> makes the next ones throw, as a mail server that refuses would.</summary>
public sealed class TestMailbox : IMailSender
{
    private readonly System.Collections.Concurrent.ConcurrentQueue<OutgoingMail> _sent = new();
    private readonly SemaphoreSlim _arrived = new(0);
    public string? Fail { get; set; }
    public IReadOnlyList<OutgoingMail> Sent => _sent.ToList();

    public Task SendAsync(OutgoingMail mail, CancellationToken cancel = default)
    {
        if (Fail is not null) throw new System.Net.Mail.SmtpException(Fail);
        _sent.Enqueue(mail);
        _arrived.Release();
        return Task.CompletedTask;
    }

    /// <summary>Waits for the next email (they are sent in the background) and returns it.</summary>
    public async Task<OutgoingMail> NextAsync(int seconds = 5)
    {
        Assert.True(await _arrived.WaitAsync(TimeSpan.FromSeconds(seconds)), "No email was sent.");
        return _sent.Last();
    }
}

/// <summary>The cloud app on an in-memory test server, with its own data folder and a clock the test controls.</summary>
public sealed class CloudFactory : WebApplicationFactory<Program>
{
    public const string AdminUser = "owner";
    public const string AdminPassword = "correct-horse-battery";

    public string DataRoot { get; } = Path.Combine(Path.GetTempPath(), "nexpos-cloud-tests-" + Guid.NewGuid().ToString("N"));
    public TestClock Clock { get; } = new();

    /// <summary>Stands in for the licence issuer's private key: the cloud under test trusts its public half instead of the real one.</summary>
    public ECDsa LicenseIssuer { get; } = LicenseCodec.CreatePrivateKey();

    /// <summary>A licence key signed by <see cref="LicenseIssuer"/> (or by <paramref name="signer"/>, to forge one).</summary>
    public string IssueLicense(LicensePlan plan, LicenseKind kind = LicenseKind.Full, int seats = 1, DateOnly? until = null, ECDsa? signer = null)
        => LicenseCodec.Encode(new LicensePayload(kind, MachineId.FromComponents(["test-cpu", "test-board", "test-disk", "test-bios"]),
            new DateOnly(2026, 11, 1), until ?? new DateOnly(2027, 11, 1), 42, "Test Shop", seats, plan), signer ?? LicenseIssuer);

    /// <summary>The passphrase of the signing key file the cloud under test issues keys with (<see cref="LicenseIssuer"/>, encrypted).</summary>
    public const string SigningPassphrase = "test-signing-passphrase";

    public string SigningKeyPath => Path.Combine(DataRoot, "signing.pem");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(DataRoot);
        if (!File.Exists(SigningKeyPath))
            File.WriteAllText(SigningKeyPath, LicenseIssuer.ExportEncryptedPkcs8PrivateKeyPem(SigningPassphrase,
                new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
        builder.UseEnvironment("Testing");
        builder.UseSetting("Cloud:LicenseSigningKeyPath", SigningKeyPath);
        builder.UseSetting("Cloud:LicensePublicKey", LicenseCodec.ExportPublicKeyBase64(LicenseIssuer));
        builder.UseSetting("Cloud:DataRoot", DataRoot);
        builder.UseSetting("Cloud:AdminUser", AdminUser);
        builder.UseSetting("Cloud:AdminPassword", AdminPassword);
        foreach (var (key, value) in Settings) builder.UseSetting(key, value);
        builder.ConfigureTestServices(services =>
        {
            services.AddSingleton<TimeProvider>(Clock);
            services.AddSingleton<IMailSender>(Mailbox);
        });
    }

    /// <summary>More settings for this test's cloud (e.g. "Cloud:Mail:Host"). Fill before the first request.</summary>
    public Dictionary<string, string?> Settings { get; } = new();

    /// <summary>Every email the cloud under test sent; nothing ever reaches a real mail server.</summary>
    public TestMailbox Mailbox { get; } = new();

    public MirrorStore Mirrors => Services.GetRequiredService<MirrorStore>();

    /// <summary>Creates client + subscription + site + token directly in the control database.</summary>
    public async Task<SeededSite> SeedSiteAsync(int subscriptionMonths = 1, string clientName = "Corner Shop")
    {
        using var scope = Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<ControlDbContext>();
        var now = Clock.GetUtcNow().UtcDateTime;

        var client = new Client { Name = clientName, CreatedAt = now };
        if (subscriptionMonths > 0)
            client.Subscription = new Subscription { StartsAt = now, ExpiresAt = now.AddMonths(subscriptionMonths) };

        var (token, hash, prefix) = DeviceTokens.Generate();
        var site = new Site { Id = Guid.NewGuid(), Name = "Main till", CreatedAt = now };
        site.Tokens.Add(new DeviceToken { TokenHash = hash, Prefix = prefix, CreatedAt = now });
        client.Sites.Add(site);
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return new SeededSite(client.Id, site.Id, token);
    }

    /// <summary>What the portal would hand the owner: a live connection link for the installation (loopback http, as the test server is).</summary>
    public async Task<string> IssueLinkAsync(Guid siteId)
    {
        using var scope = Services.CreateScope();
        var issued = await scope.ServiceProvider.GetRequiredService<EnrollmentService>().IssueAsync(siteId);
        return $"http://localhost/enroll/{issued.Display}";
    }

    public async Task<T> WithControlDbAsync<T>(Func<ControlDbContext, Task<T>> action)
    {
        using var scope = Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<ControlDbContext>());
    }

    public HttpClient DeviceClient(string token)
    {
        var client = CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(DataRoot)) Directory.Delete(DataRoot, recursive: true); } catch (IOException) { /* temp folder; the OS cleans it */ }
    }
}

public sealed record SeededSite(int ClientId, Guid SiteId, string Token);

/// <summary>A real till database (file, fully migrated, with the app's own seed data) plus the sync plumbing around it.</summary>
public sealed class TillDb : IDisposable
{
    public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"nexpos-till-{Guid.NewGuid():N}.db");
    public string ConnectionString => $"Data Source={Path}";
    public SyncSchema Schema { get; }

    public TillDb()
    {
        using var context = CreateContext();
        context.Database.Migrate();
        Schema = SyncSchema.FromModel(context.Model);
    }

    public ErpDbContext CreateContext()
        => new(new DbContextOptionsBuilder<ErpDbContext>().UseSqlite(ConnectionString).Options);

    public SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection(ConnectionString);
        connection.Open();
        return connection;
    }

    public void EnableSync()
    {
        using var connection = OpenRaw();
        SyncTriggers.Install(connection, Schema);
    }

    public SyncPusher Pusher(ISyncTransport transport, SyncStatus? status = null, int batchSize = 500, RowCipher? cipher = null)
        => new(Schema, ConnectionString, transport, status ?? new SyncStatus(), TimeProvider.System, null, batchSize, cipher);

    public async Task<int> AddCustomerAsync(string first, string city = "Beirut")
    {
        await using var context = CreateContext();
        var customer = new Customer(first, "Test", $"{first.ToLowerInvariant()}@example.com") { City = city };
        context.Customers.Add(customer);
        await context.SaveChangesAsync();
        return customer.Id;
    }

    public async Task<int> AddProductAsync(string name, string barcode, decimal? costPrice = null)
    {
        await using var context = CreateContext();
        var product = new Product
        {
            Name = name,
            Barcode = barcode,
            CostPrice = costPrice,
            SupplierId = await context.Suppliers.Select(s => s.Id).FirstAsync(),
            CategoryId = await context.ProductCategories.Select(c => c.Id).FirstAsync(),
            CurrencyId = await context.Currencies.Select(c => c.Id).FirstAsync(),
        };
        context.Products.Add(product);
        await context.SaveChangesAsync();
        return product.Id;
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
            try { File.Delete(Path + suffix); } catch (IOException) { /* temp file */ }
    }
}

public static class SqlHelper
{
    public static T? Scalar<T>(string path, string sql, bool readOnly = true)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWrite,
        }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        var value = cmd.ExecuteScalar();
        return value is null or DBNull ? default : (T)Convert.ChangeType(value, typeof(T));
    }

    /// <summary>
    /// Every byte of a SQLite file and its write-ahead log as text, for proving a value is nowhere in it, not even in free pages
    /// or old log frames. Reads while the database is open.
    /// </summary>
    public static string RawText(string path)
    {
        var all = new System.Text.StringBuilder();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            if (!File.Exists(path + suffix)) continue;
            using var stream = File.Open(path + suffix, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            all.Append(System.Text.Encoding.Latin1.GetString(memory.ToArray()));
        }
        return all.ToString();
    }

    public static void Exec(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        connection.Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}

/// <summary>Sends batches to the in-memory cloud with the device token, the same way a till does over HTTP.</summary>
public static class Transports
{
    public static HttpSyncTransport To(CloudFactory factory, string token) => new(factory.DeviceClient(token));
}

/// <summary>Fails (before or after the cloud has applied the batch) to prove a dropped connection never loses or duplicates data.</summary>
public sealed class FlakyTransport(ISyncTransport inner, bool failAfterDelivery) : ISyncTransport
{
    public int FailuresLeft { get; set; } = 1;
    public int Calls { get; private set; }

    public async Task<SyncAck> PushAsync(SyncBatch batch, CancellationToken ct)
    {
        Calls++;
        if (FailuresLeft > 0 && !failAfterDelivery)
        {
            FailuresLeft--;
            throw new SyncTransportException("network", "simulated outage", retryable: true);
        }
        var ack = await inner.PushAsync(batch, ct);
        if (FailuresLeft > 0)
        {
            FailuresLeft--;
            throw new SyncTransportException("network", "simulated: answer lost", retryable: true);
        }
        return ack;
    }
}

/// <summary>The provider console's API (/api/admin/v1), signed in as the seeded admin: what the console at /console does.</summary>
public static class ConsoleApi
{
    public const string Api = "/api/admin/v1";

    public static async Task<HttpClient> SignedInAsync(CloudFactory cloud, string device = "Test console")
    {
        var c = cloud.CreateClient(new() { AllowAutoRedirect = false });
        var login = await c.PostAsJsonAsync($"{Api}/auth/login",
            new { username = CloudFactory.AdminUser, password = CloudFactory.AdminPassword, deviceName = device });
        Assert.Equal(System.Net.HttpStatusCode.OK, login.StatusCode);
        var token = (await login.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        c.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return c;
    }

    /// <summary>The body as JSON, after checking the status (200 unless said otherwise).</summary>
    public static async Task<JsonElement> JsonAsync(HttpResponseMessage r, System.Net.HttpStatusCode expected = System.Net.HttpStatusCode.OK)
    {
        var body = await r.Content.ReadAsStringAsync();
        Assert.True(r.StatusCode == expected, $"Expected {expected}, got {r.StatusCode}: {body}");
        return body.Length == 0 ? default : JsonDocument.Parse(body).RootElement.Clone();
    }

    public static async Task<JsonElement> GetJsonAsync(this HttpClient c, string url) => await JsonAsync(await c.GetAsync(url));

    /// <summary>A refused request: its 400 code and message.</summary>
    public static async Task<(string Code, string Message)> RefusedAsync(HttpResponseMessage r)
    {
        var json = await JsonAsync(r, System.Net.HttpStatusCode.BadRequest);
        return (json.GetProperty("code").GetString()!, json.GetProperty("message").GetString()!);
    }

    /// <summary>The client's history texts, newest first.</summary>
    public static async Task<List<string>> EventsAsync(this HttpClient c, int clientId)
        => (await c.GetJsonAsync($"{Api}/clients/{clientId}/events")).EnumerateArray().Select(e => e.GetProperty("text").GetString()!).ToList();

    /// <summary>The overview's attention items: title, reason and where they point.</summary>
    public static async Task<List<(string Title, string Reason, string? Path, int? ClientId)>> AttentionAsync(this HttpClient c)
        => (await c.GetJsonAsync($"{Api}/overview")).GetProperty("attention").EnumerateArray()
            .Select(a => (a.GetProperty("title").GetString()!, a.GetProperty("reason").GetString()!,
                a.TryGetProperty("portalPath", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null,
                a.TryGetProperty("clientId", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt32() : (int?)null))
            .ToList();
}
