using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Sync;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// Branches in the Cloud (docs/online/BRANCHES-PLAN.md, phase 3). The owner's rule: a branch never reaches another branch, and only admins
/// see all branches. These tests are the "done when" of phase 3: a branch 2 login AND a branch 2 PC are refused everything of branch 1
/// (data, changes, logins, menu orders and even its name), and an admin opens both branches with one sign-in.
/// </summary>
public class BranchIsolationTests : IClassFixture<CloudFactory>
{
    private const int FastIterations = LoginKey.MinIterations;
    private const string Password = "Correct horse 42";
    private const string Branch = OwnerAuth.BranchHeader;
    private readonly CloudFactory _cloud;

    public BranchIsolationTests(CloudFactory cloud) => _cloud = cloud;

    // ---- a client with two branches, each with its own PC and key ----

    private sealed record ShopBranch(Guid Id, string Name, string Token, DataKey Key, PhoneLogins Logins, string Folder);

    private sealed record Shop(int ClientId, ShopBranch One, ShopBranch Two) : IDisposable
    {
        public void Dispose()
        {
            foreach (var f in new[] { One.Folder, Two.Folder }) try { Directory.Delete(f, true); } catch (IOException) { }
        }
    }

    private sealed class ToCloud(CloudFactory cloud) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(cloud.Server.CreateHandler(), disposeHandler: true);
    }

    private ShopBranch PcOf(Guid id, string name, string token)
    {
        var folder = Path.Combine(Path.GetTempPath(), "coduo-branch-" + Guid.NewGuid().ToString("N"));
        var store = new OnlineSettingsStore(Path.Combine(folder, "online.json"), new OnlineSettings());
        var key = DataKey.Generate();
        store.Save(new OnlineSettings { Enabled = true, CloudUrl = "http://localhost", DeviceToken = token, DataKeyBase64 = key.ToBase64() });
        return new ShopBranch(id, name, token, key, new PhoneLogins(store, new ToCloud(_cloud), FastIterations), folder);
    }

    private async Task<Shop> TwoBranchesAsync()
    {
        var tag = Guid.NewGuid().ToString("N")[..6];
        var seeded = await _cloud.SeedSiteAsync(clientName: "Two Branch Co " + tag);
        var (twoId, twoToken) = await _cloud.WithControlDbAsync(async db =>
        {
            var client = await db.Clients.Include(c => c.Sites).FirstAsync(c => c.Id == seeded.ClientId);
            client.Sites[0].Name = "Hamra " + tag;
            client.LastBranchNumber = 2;
            var (token, hash, prefix) = DeviceTokens.Generate();
            var two = new Site { Id = Guid.NewGuid(), ClientId = client.Id, Name = "Verdun " + tag, BranchNumber = 2, CreatedAt = _cloud.Clock.GetUtcNow().UtcDateTime.AddMinutes(1) };
            two.Tokens.Add(new DeviceToken { TokenHash = hash, Prefix = prefix, CreatedAt = two.CreatedAt });
            db.Sites.Add(two);
            await db.SaveChangesAsync();
            return (two.Id, token);
        });
        return new Shop(seeded.ClientId, PcOf(seeded.SiteId, "Hamra " + tag, seeded.Token), PcOf(twoId, "Verdun " + tag, twoToken));
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}@shop.example";

    /// <summary>What a till does: encrypts a product with its own key and pushes it through the real sync API.</summary>
    private async Task PushProductAsync(ShopBranch branch, long id, string name)
    {
        var change = new SyncChange("Products", id, false, null, branch.Key.Cipher().Encrypt("Products", id, new Dictionary<string, object?> { ["Name"] = name }));
        var response = await _cloud.DeviceClient(branch.Token).PostAsJsonAsync("api/sync/push", new SyncBatch("", 0, 1, true, [change]), SyncWire.Json);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private sealed record Phone(HttpClient Http, JsonElement Body, string? Salt, int Iterations);

    /// <summary>What the phone app and the owner website do: ask how to stretch, stretch, send the proof (or the password, for a console login).</summary>
    private async Task<Phone> SignInAsync(string signIn, string password, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var http = _cloud.CreateClient();
        var pre = await ConsoleApi.JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/prelogin", new { email = signIn }));
        string? salt = null;
        var iterations = 0;
        HttpResponseMessage response;
        if (pre.GetProperty("kdf").GetString() == LoginKey.Kdf)
        {
            salt = pre.GetProperty("salt").GetString()!;
            iterations = pre.GetProperty("iterations").GetInt32();
            response = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = signIn, proof = LoginKey.Proof(password, salt, iterations) });
        }
        else
        {
            response = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = signIn, password });
        }
        var body = await ConsoleApi.JsonAsync(response, expected);
        if (expected == HttpStatusCode.OK)
            http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        return new Phone(http, body, salt, iterations);
    }

    private static HttpRequestMessage To(HttpMethod method, string url, Guid? branch = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (branch is { } b) request.Headers.Add(Branch, b.ToString());
        if (body is not null) request.Content = JsonContent.Create(body);
        return request;
    }

    private static async Task<(HttpStatusCode Status, string Body)> SendAsync(HttpClient http, HttpMethod method, string url, Guid? branch = null, object? body = null, string? idempotency = null)
    {
        using var request = To(method, url, branch, body);
        if (idempotency is not null) request.Headers.Add("Idempotency-Key", idempotency);
        using var response = await http.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    private static string Sealed(DataKey key, string type, object body)
        => key.Cipher().Seal(CommandSeal.CommandPurpose, type, JsonSerializer.SerializeToUtf8Bytes(new { k = Guid.NewGuid().ToString("N"), body }));

    // ---- a branch login ----

    [Fact]
    public async Task A_branch_2_login_is_refused_everything_of_branch_1_even_its_name()
    {
        using var shop = await TwoBranchesAsync();
        await PushProductAsync(shop.One, 1, "Only in Hamra");
        await PushProductAsync(shop.Two, 1, "Only in Verdun");
        var signIn = Unique("verdun");
        await shop.Two.Logins.AddAsync(signIn, "Rami", "owner", Password, CancellationToken.None);

        var phone = await SignInAsync(signIn, Password);

        // Signing in: its own branch, its own key, and not a word about branch 1.
        Assert.False(phone.Body.GetProperty("isAdmin").GetBoolean());
        var branches = phone.Body.GetProperty("branches").EnumerateArray().ToList();
        Assert.Single(branches);
        Assert.Equal(shop.Two.Id, branches[0].GetProperty("id").GetGuid());
        Assert.Equal("B2", branches[0].GetProperty("code").GetString());
        Assert.Equal(shop.Two.Name, phone.Body.GetProperty("siteName").GetString());
        var opened = LoginKey.Unlock(phone.Body.GetProperty("wrappedKey").GetString()!, Password, phone.Salt!, phone.Iterations);
        Assert.Equal(shop.Two.Key.ToBase64(), opened.ToBase64());
        Assert.DoesNotContain(shop.One.Name, phone.Body.GetRawText());
        Assert.DoesNotContain(shop.One.Id.ToString(), phone.Body.GetRawText(), StringComparison.OrdinalIgnoreCase);

        var list = await SendAsync(phone.Http, HttpMethod.Get, "/owner/v1/branches");
        Assert.Equal(HttpStatusCode.OK, list.Status);
        Assert.DoesNotContain(shop.One.Name, list.Body);
        var me = await SendAsync(phone.Http, HttpMethod.Get, "/owner/v1/me");
        Assert.Contains(shop.Two.Name, me.Body);
        Assert.DoesNotContain(shop.One.Name, me.Body);

        // Its own data, without asking for a branch.
        var own = await ConsoleApi.JsonAsync(await phone.Http.GetAsync("/owner/v1/rows?table=Products"));
        var row = Assert.Single(own.GetProperty("rows").EnumerateArray());
        Assert.Equal("Only in Verdun", shop.Two.Key.Cipher().Decrypt("Products", 1, row.GetProperty("payload").GetString()!)["Name"]?.ToString());

        // Branch 1, asked for by its id: exactly what a branch that does not exist gets.
        var nowhere = Guid.NewGuid();
        foreach (var (method, url) in new[]
                 {
                     (HttpMethod.Get, "/owner/v1/me"), (HttpMethod.Get, "/owner/v1/rows?table=Products"), (HttpMethod.Get, "/owner/v1/row-ids?table=Products"),
                     (HttpMethod.Get, "/owner/v1/rows?table=Receipts&newest=true"), (HttpMethod.Get, "/owner/v1/lookups"), (HttpMethod.Get, "/owner/v1/commands"),
                 })
        {
            var toOne = await SendAsync(phone.Http, method, url, shop.One.Id);
            var toNothing = await SendAsync(phone.Http, method, url, nowhere);
            Assert.True(toOne.Status == HttpStatusCode.NotFound, $"{url} gave {toOne.Status}: {toOne.Body}");
            Assert.Equal(toNothing, toOne);
            Assert.DoesNotContain("Only in Hamra", toOne.Body);
            Assert.DoesNotContain(shop.One.Name, toOne.Body);
        }

        // The same for many tables in one trip: its own branch without asking, nothing of branch 1.
        var many = new { reads = new[] { new { table = "Products", count = true }, new { table = "Receipts", count = true } } };
        var ownMany = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/read", null, many);
        Assert.Equal(HttpStatusCode.OK, ownMany.Status);
        Assert.DoesNotContain(shop.One.Name, ownMany.Body);
        var manyOfOne = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/read", shop.One.Id, many);
        Assert.Equal(HttpStatusCode.NotFound, manyOfOne.Status);
        Assert.Equal(await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/read", nowhere, many), manyOfOne);

        // A change for branch 1 is not queued; one without a header goes to its own branch only.
        var change = new { enc = Sealed(shop.Two.Key, "customer.create", new { firstName = "Nadim" }) };
        var refused = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/customers", shop.One.Id, change, "key-to-branch-one");
        Assert.Equal(HttpStatusCode.NotFound, refused.Status);
        var queued = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/customers", null, change, "key-to-own-branch");
        Assert.Equal(HttpStatusCode.Accepted, queued.Status);
        var sites = await _cloud.WithControlDbAsync(db => db.SiteCommands.Where(c => c.IdempotencyKey == "key-to-own-branch" || c.IdempotencyKey == "key-to-branch-one")
            .Select(c => c.SiteId).ToListAsync());
        Assert.Equal([shop.Two.Id], sites);

        // Its key cannot be added for branch 1 (it is no admin, and branch 1 is not there for it).
        var put = await SendAsync(phone.Http, HttpMethod.Put, $"/owner/v1/branches/{shop.One.Id}/key", null, new { wrappedKey = "e1.AAAA" });
        Assert.Equal(HttpStatusCode.NotFound, put.Status);
    }

    [Fact]
    public async Task A_branch_login_cannot_reach_a_change_made_at_branch_1()
    {
        using var shop = await TwoBranchesAsync();
        var hamra = Unique("hamra");
        var verdun = Unique("verdun");
        await shop.One.Logins.AddAsync(hamra, "Lina", "owner", Password, CancellationToken.None);
        await shop.Two.Logins.AddAsync(verdun, "Rami", "owner", Password, CancellationToken.None);
        var one = await SignInAsync(hamra, Password);
        var two = await SignInAsync(verdun, Password);

        var made = await SendAsync(one.Http, HttpMethod.Post, "/owner/v1/customers", null,
            new { enc = Sealed(shop.One.Key, "customer.create", new { firstName = "Hiba" }) }, "made-at-hamra");
        Assert.Equal(HttpStatusCode.Accepted, made.Status);
        var id = JsonDocument.Parse(made.Body).RootElement.GetProperty("id").GetGuid();

        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(two.Http, HttpMethod.Get, $"/owner/v1/commands/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(two.Http, HttpMethod.Delete, $"/owner/v1/commands/{id}")).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(two.Http, HttpMethod.Get, $"/owner/v1/commands/{id}", shop.One.Id)).Status);
        var listed = await SendAsync(two.Http, HttpMethod.Get, "/owner/v1/commands");
        Assert.DoesNotContain(id.ToString(), listed.Body, StringComparison.OrdinalIgnoreCase);

        // And branch 2's PC is never handed it.
        var pending = await _cloud.DeviceClient(shop.Two.Token).GetAsync("api/sync/commands");
        Assert.True(pending.IsSuccessStatusCode);
        Assert.DoesNotContain(id.ToString(), await pending.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
        // Sealed with branch 1's key, it would not open at branch 2 anyway: each branch has its own.
        var payload = JsonDocument.Parse(made.Body).RootElement.GetProperty("payload");
        Assert.Null(CommandSeal.Open(shop.Two.Key.Cipher(), "customer.create", payload));
        Assert.NotNull(CommandSeal.Open(shop.One.Key.Cipher(), "customer.create", payload));
    }

    // ---- a branch PC ----

    [Fact]
    public async Task A_branch_2_pc_lists_and_changes_only_its_own_logins()
    {
        using var shop = await TwoBranchesAsync();
        var hamra = Unique("hamra");
        var verdun = Unique("verdun");
        var lina = await shop.One.Logins.AddAsync(hamra, "Lina", "owner", Password, CancellationToken.None);
        await shop.Two.Logins.AddAsync(verdun, "Rami", "manager", Password, CancellationToken.None);
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var admin = await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = Unique("boss"), password = "boss-password-1", role = "owner", isAdmin = true }), HttpStatusCode.Created);
        var adminId = admin.GetProperty("login").GetProperty("id").GetInt32();

        var seen = await shop.Two.Logins.ListAsync(CancellationToken.None);
        Assert.Equal([verdun], seen.Select(l => l.SignIn).ToArray());

        // Branch 1's login and the admin are "not found" to it, whatever it tries.
        var pc2 = _cloud.DeviceClient(shop.Two.Token);
        foreach (var target in new[] { lina.Id, adminId })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await pc2.DeleteAsync($"api/sync/phone-logins/{target}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await pc2.PutAsJsonAsync($"api/sync/phone-logins/{target}/role", new { role = "staff" })).StatusCode);
            var locked = LoginKey.Lock(shop.Two.Key, "taken over 123", FastIterations);
            Assert.Equal(HttpStatusCode.NotFound, (await pc2.PutAsJsonAsync($"api/sync/phone-logins/{target}/password",
                new { salt = locked.Salt, iterations = locked.Iterations, proof = locked.Proof, wrappedKey = locked.WrappedKey })).StatusCode);
        }

        // Nothing changed for them: branch 1's login still signs in with its own password and opens branch 1.
        var one = await SignInAsync(hamra, Password);
        Assert.Equal(shop.One.Key.ToBase64(), LoginKey.Unlock(one.Body.GetProperty("wrappedKey").GetString()!, Password, one.Salt!, one.Iterations).ToBase64());
        Assert.Equal("owner", one.Body.GetProperty("role").GetString());
        var logins = await ConsoleApi.JsonAsync(await console.GetAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins"));
        Assert.Equal(3, logins.GetArrayLength());
    }

    // ---- the online menu ----

    [Fact]
    public async Task With_two_branches_a_branch_login_sees_its_own_menu_orders_and_only_an_admin_edits_the_menu()
    {
        using var shop = await TwoBranchesAsync();
        var verdun = Unique("verdun");
        await shop.Two.Logins.AddAsync(verdun, "Rami", "owner", Password, CancellationToken.None);
        var (forOne, forTwo) = await _cloud.WithControlDbAsync(async db =>
        {
            var now = _cloud.Clock.GetUtcNow().UtcDateTime;
            var menu = new Menu { ClientId = shop.ClientId, Slug = "two-" + Guid.NewGuid().ToString("N")[..8], Title = "Two", PreviewKey = "p", CreatedAt = now, UpdatedAt = now };
            db.Menus.Add(menu);
            await db.SaveChangesAsync();
            MenuOrder Order(Guid site, string branch, int number) => new()
            {
                MenuId = menu.Id, Number = number, Token = Guid.NewGuid().ToString("N"), SiteId = site, BranchName = branch, GuestName = "Guest of " + branch,
                Status = MenuOrderStatus.New, CreatedAt = now, UpdatedAt = now,
            };
            var a = Order(shop.One.Id, shop.One.Name, 101);
            var b = Order(shop.Two.Id, shop.Two.Name, 102);
            db.MenuOrders.AddRange(a, b);
            await db.SaveChangesAsync();
            return (a.Id, b.Id);
        });

        var phone = await SignInAsync(verdun, Password);
        var orders = await SendAsync(phone.Http, HttpMethod.Get, "/menu/v1/orders");
        Assert.Equal(HttpStatusCode.OK, orders.Status);
        Assert.Contains("Guest of " + shop.Two.Name, orders.Body);
        Assert.DoesNotContain(shop.One.Name, orders.Body);
        Assert.Equal(HttpStatusCode.NotFound, (await SendAsync(phone.Http, HttpMethod.Put, $"/menu/v1/orders/{forOne}", null, new { status = "accepted" })).Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(phone.Http, HttpMethod.Put, $"/menu/v1/orders/{forTwo}", null, new { status = "accepted" })).Status);

        // The menu is shared by both branches, so a branch login does not open the editor (which also names every branch).
        var editor = await SendAsync(phone.Http, HttpMethod.Get, "/menu/v1/editor");
        Assert.Equal(HttpStatusCode.Forbidden, editor.Status);
        Assert.Contains("admin_only", editor.Body);
        Assert.DoesNotContain(shop.One.Name, editor.Body);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(phone.Http, HttpMethod.Put, "/menu/v1/settings", null, new { title = "Mine now" })).Status);

        // An admin does both.
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var boss = Unique("boss");
        await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = boss, password = "boss-password-1", role = "owner", isAdmin = true }), HttpStatusCode.Created);
        var admin = await SignInAsync(boss, "boss-password-1");
        var all = await SendAsync(admin.Http, HttpMethod.Get, "/menu/v1/orders");
        Assert.Contains("Guest of " + shop.One.Name, all.Body);
        Assert.Contains("Guest of " + shop.Two.Name, all.Body);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(admin.Http, HttpMethod.Get, "/menu/v1/editor")).Status);
    }

    [Fact]
    public async Task With_one_branch_its_login_runs_the_menu_as_before()
    {
        var seeded = await _cloud.SeedSiteAsync(clientName: "One Branch " + Guid.NewGuid().ToString("N")[..6]);
        using var pc = new Disposable(PcOf(seeded.SiteId, "Main till", seeded.Token));
        var signIn = Unique("solo");
        await pc.Branch.Logins.AddAsync(signIn, "Solo", "owner", Password, CancellationToken.None);
        var phone = await SignInAsync(signIn, Password);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(phone.Http, HttpMethod.Get, "/menu/v1/editor")).Status);
    }

    private sealed class Disposable(ShopBranch branch) : IDisposable
    {
        public ShopBranch Branch => branch;
        public void Dispose() { try { Directory.Delete(branch.Folder, true); } catch (IOException) { } }
    }

    // ---- the admin ----

    [Fact]
    public async Task An_admin_opens_both_branches_with_one_sign_in_and_its_password_change_locks_them_again()
    {
        using var shop = await TwoBranchesAsync();
        await PushProductAsync(shop.One, 1, "Only in Hamra");
        await PushProductAsync(shop.Two, 1, "Only in Verdun");
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var boss = Unique("boss");
        const string first = "boss-password-1";
        await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = boss, password = first, role = "owner", isAdmin = true }), HttpStatusCode.Created);

        // Made in the console, it opens no data yet: the cloud does not have the keys to give.
        var start = await SignInAsync(boss, first);
        Assert.True(start.Body.GetProperty("isAdmin").GetBoolean());
        Assert.Equal("recovery_code", start.Body.GetProperty("unlock").GetString());
        var listed = start.Body.GetProperty("branches").EnumerateArray().ToList();
        Assert.Equal([shop.One.Id, shop.Two.Id], listed.Select(b => b.GetProperty("id").GetGuid()).ToArray());
        Assert.All(listed, b => Assert.Equal(JsonValueKind.Null, b.GetProperty("wrappedKey").ValueKind));

        // It types branch 1's recovery code on its own device, which locks that key with its password (the cloud checks the proof).
        var locked = LoginKey.Lock(shop.One.Key, first, FastIterations);
        var switched = await SendAsync(start.Http, HttpMethod.Post, "/owner/v1/auth/password-unlock", shop.One.Id,
            new { password = first, salt = locked.Salt, iterations = locked.Iterations, proof = locked.Proof, wrappedKey = locked.WrappedKey });
        Assert.Equal(HttpStatusCode.OK, switched.Status);
        // Then branch 2's code: locked with the same salt, so one password opens both.
        var two = LoginKey.LockWith(shop.Two.Key, first, locked.Salt, locked.Iterations);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(start.Http, HttpMethod.Put, $"/owner/v1/branches/{shop.Two.Id}/key", null, new { wrappedKey = two })).Status);

        // One sign-in, both branches.
        var phone = await SignInAsync(boss, first);
        var keys = phone.Body.GetProperty("branches").EnumerateArray()
            .ToDictionary(b => b.GetProperty("id").GetGuid(), b => LoginKey.Unlock(b.GetProperty("wrappedKey").GetString()!, first, phone.Salt!, phone.Iterations));
        Assert.Equal(shop.One.Key.ToBase64(), keys[shop.One.Id].ToBase64());
        Assert.Equal(shop.Two.Key.ToBase64(), keys[shop.Two.Id].ToBase64());
        foreach (var (branch, name) in new[] { (shop.One, "Only in Hamra"), (shop.Two, "Only in Verdun") })
        {
            var (status, body) = await SendAsync(phone.Http, HttpMethod.Get, "/owner/v1/rows?table=Products", branch.Id);
            Assert.Equal(HttpStatusCode.OK, status);
            var row = JsonDocument.Parse(body).RootElement.GetProperty("rows")[0];
            Assert.Equal(name, keys[branch.Id].Cipher().Decrypt("Products", 1, row.GetProperty("payload").GetString()!)["Name"]?.ToString());
        }
        // A change it sends for branch 2 is queued for branch 2.
        Assert.Equal(HttpStatusCode.Accepted, (await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/customers", shop.Two.Id,
            new { enc = Sealed(keys[shop.Two.Id], "customer.create", new { firstName = "Joe" }) }, "admin-to-two")).Status);
        Assert.Equal(shop.Two.Id, await _cloud.WithControlDbAsync(db => db.SiteCommands.Where(c => c.IdempotencyKey == "admin-to-two").Select(c => c.SiteId).SingleAsync()));

        // It changes its password on its own device: every key is locked again; the old password and its other devices are out.
        const string second = "boss-password-2";
        var fresh = LoginKey.Lock(keys[shop.One.Id], second, FastIterations);
        var changed = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/auth/password", null, new
        {
            proof = LoginKey.Proof(first, phone.Salt!, phone.Iterations), salt = fresh.Salt, iterations = fresh.Iterations, newProof = fresh.Proof,
            keys = new[]
            {
                new { branchId = shop.One.Id, wrappedKey = fresh.WrappedKey },
                new { branchId = shop.Two.Id, wrappedKey = LoginKey.LockWith(keys[shop.Two.Id], second, fresh.Salt, fresh.Iterations) },
            },
        });
        Assert.Equal(HttpStatusCode.OK, changed.Status);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(phone.Http, HttpMethod.Get, "/owner/v1/me")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await SendAsync(start.Http, HttpMethod.Get, "/owner/v1/me")).Status);
        await SignInAsync(boss, first, HttpStatusCode.Unauthorized);
        var again = await SignInAsync(boss, second);
        foreach (var b in again.Body.GetProperty("branches").EnumerateArray())
            Assert.Equal(keys[b.GetProperty("id").GetGuid()].ToBase64(),
                LoginKey.Unlock(b.GetProperty("wrappedKey").GetString()!, second, again.Salt!, again.Iterations).ToBase64());
    }

    [Fact]
    public async Task A_branch_login_changes_its_password_at_its_shop_pc_not_on_the_phone()
    {
        using var shop = await TwoBranchesAsync();
        var verdun = Unique("verdun");
        await shop.Two.Logins.AddAsync(verdun, "Rami", "owner", Password, CancellationToken.None);
        var phone = await SignInAsync(verdun, Password);
        var fresh = LoginKey.Lock(shop.Two.Key, "new password 9", FastIterations);
        var tried = await SendAsync(phone.Http, HttpMethod.Post, "/owner/v1/auth/password", null, new
        {
            proof = LoginKey.Proof(Password, phone.Salt!, phone.Iterations), salt = fresh.Salt, iterations = fresh.Iterations, newProof = fresh.Proof,
            keys = new[] { new { branchId = shop.Two.Id, wrappedKey = fresh.WrappedKey } },
        });
        Assert.Equal(HttpStatusCode.Forbidden, tried.Status);
        Assert.Contains("password_on_shop_pc", tried.Body);
    }

    // ---- the console ----

    [Fact]
    public async Task Making_a_branch_login_an_admin_keeps_its_key_and_moving_it_needs_a_key_for_the_branch()
    {
        using var shop = await TwoBranchesAsync();
        var hamra = Unique("hamra");
        var lina = await shop.One.Logins.AddAsync(hamra, "Lina", "owner", Password, CancellationToken.None);
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var url = $"{ConsoleApi.Api}/clients/{shop.ClientId}/logins/{lina.Id}";

        var made = await ConsoleApi.JsonAsync(await console.PutAsJsonAsync(url, new { isAdmin = true }));
        Assert.True(made.GetProperty("isAdmin").GetBoolean());
        Assert.Equal(JsonValueKind.Null, made.GetProperty("siteId").ValueKind);

        // Same password; branch 1 still opens, and branch 2 waits for its recovery code. It left branch 1's PC's list.
        var phone = await SignInAsync(hamra, Password);
        var branches = phone.Body.GetProperty("branches").EnumerateArray().ToDictionary(b => b.GetProperty("id").GetGuid(), b => b.GetProperty("wrappedKey"));
        Assert.Equal(shop.One.Key.ToBase64(), LoginKey.Unlock(branches[shop.One.Id].GetString()!, Password, phone.Salt!, phone.Iterations).ToBase64());
        Assert.Equal(JsonValueKind.Null, branches[shop.Two.Id].ValueKind);
        Assert.Empty(await shop.One.Logins.ListAsync(CancellationToken.None));

        // Back to a branch it holds no key for: refused, with the way out. To branch 1: it keeps its key.
        var (code, _) = await ConsoleApi.RefusedAsync(await console.PutAsJsonAsync(url, new { isAdmin = false, siteId = shop.Two.Id }));
        Assert.Equal("no_branch_key", code);
        var back = await ConsoleApi.JsonAsync(await console.PutAsJsonAsync(url, new { isAdmin = false, siteId = shop.One.Id }));
        Assert.Equal(shop.One.Id, back.GetProperty("siteId").GetGuid());
        var home = await SignInAsync(hamra, Password);
        Assert.Equal(shop.One.Key.ToBase64(), LoginKey.Unlock(home.Body.GetProperty("wrappedKey").GetString()!, Password, home.Salt!, home.Iterations).ToBase64());
        Assert.Single(home.Body.GetProperty("branches").EnumerateArray());
    }

    [Fact]
    public async Task With_several_branches_a_console_login_must_name_its_branch()
    {
        using var shop = await TwoBranchesAsync();
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var (code, _) = await ConsoleApi.RefusedAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = Unique("who"), role = "staff" }));
        Assert.Equal("branch_required", code);
        var other = await _cloud.SeedSiteAsync(clientName: "Someone else");
        (code, _) = await ConsoleApi.RefusedAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = Unique("who"), role = "staff", siteId = other.SiteId }));
        Assert.Equal("bad_branch", code);
        var made = await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins",
            new { signIn = Unique("who"), role = "staff", siteId = shop.Two.Id }), HttpStatusCode.Created);
        Assert.Equal(shop.Two.Id, made.GetProperty("login").GetProperty("siteId").GetGuid());
        Assert.Single(await shop.Two.Logins.ListAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Removing_a_branch_takes_its_logins_but_the_admin_keeps_the_other_branch()
    {
        using var shop = await TwoBranchesAsync();
        var verdun = Unique("verdun");
        await shop.Two.Logins.AddAsync(verdun, "Rami", "owner", Password, CancellationToken.None);
        var hamra = Unique("hamra");
        var lina = await shop.One.Logins.AddAsync(hamra, "Lina", "owner", Password, CancellationToken.None);
        var console = await ConsoleApi.SignedInAsync(_cloud);
        await ConsoleApi.JsonAsync(await console.PutAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/logins/{lina.Id}", new { isAdmin = true }));

        Assert.Equal(HttpStatusCode.NoContent, (await console.DeleteAsync($"{ConsoleApi.Api}/sites/{shop.Two.Id}")).StatusCode);

        // Branch 2's login is gone with it (it must never be left without a branch while branch 1 exists).
        await SignInAsync(verdun, Password, HttpStatusCode.Unauthorized);
        var admin = await SignInAsync(hamra, Password);
        Assert.Equal([shop.One.Id], admin.Body.GetProperty("branches").EnumerateArray().Select(b => b.GetProperty("id").GetGuid()).ToArray());

        // A new branch never takes the removed one's number, so its receipt numbers cannot repeat B2's.
        var added = await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{shop.ClientId}/sites", new { name = "Achrafieh" }), HttpStatusCode.Created);
        Assert.Equal(3, added.GetProperty("detail").GetProperty("site").GetProperty("number").GetInt32());
        Assert.Equal("B3", added.GetProperty("detail").GetProperty("site").GetProperty("code").GetString());
        Assert.StartsWith("http", added.GetProperty("link").GetProperty("url").GetString());
    }

    [Fact]
    public async Task Removing_a_clients_last_branch_keeps_its_logins_for_the_next_one()
    {
        var console = await ConsoleApi.SignedInAsync(_cloud);
        var seeded = await _cloud.SeedSiteAsync(clientName: "Moving shop " + Guid.NewGuid().ToString("N")[..6]);
        var signIn = Unique("owner");
        var login = await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{seeded.ClientId}/logins",
            new { signIn, password = "owner-password-1", role = "owner" }), HttpStatusCode.Created);
        Assert.Equal(seeded.SiteId, login.GetProperty("login").GetProperty("siteId").GetGuid());

        Assert.Equal(HttpStatusCode.NoContent, (await console.DeleteAsync($"{ConsoleApi.Api}/sites/{seeded.SiteId}")).StatusCode);
        var added = await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{seeded.ClientId}/sites", new { name = "New place" }), HttpStatusCode.Created);
        var newId = added.GetProperty("detail").GetProperty("site").GetProperty("id").GetGuid();

        var phone = await SignInAsync(signIn, "owner-password-1");
        Assert.Equal(newId, phone.Body.GetProperty("branches")[0].GetProperty("id").GetGuid());

        // A second branch does not pull it along.
        await ConsoleApi.JsonAsync(await console.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{seeded.ClientId}/sites", new { name = "Second place" }), HttpStatusCode.Created);
        var later = await SignInAsync(signIn, "owner-password-1");
        Assert.Single(later.Body.GetProperty("branches").EnumerateArray());
    }

    // ---- upgrading ----

    [Fact]
    public async Task Upgrading_numbers_each_clients_branches_and_keeps_every_login_on_the_branch_it_opened()
    {
        var path = Path.Combine(Path.GetTempPath(), $"branch-upgrade-{Guid.NewGuid():N}.db");
        var options = new DbContextOptionsBuilder<ControlDbContext>().UseSqlite($"Data Source={path}").Options;
        string Id() => Guid.NewGuid().ToString().ToUpperInvariant();
        var (a, b, c, d) = (Id(), Id(), Id(), Id());
        try
        {
            await using (var db = new ControlDbContext(options))
            {
                await db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>().MigrateAsync("20261214164338_AddSectionShowItemPictures");
                await db.Database.ExecuteSqlRawAsync($"""
                    INSERT INTO Clients (Id, Name, CreatedAt, IsActive) VALUES (1, 'Two shops', '2026-11-01 00:00:00', 1);
                    INSERT INTO Clients (Id, Name, CreatedAt, IsActive) VALUES (2, 'Moved shop', '2026-11-01 00:00:00', 1);
                    INSERT INTO Clients (Id, Name, CreatedAt, IsActive) VALUES (3, 'Menu only', '2026-11-01 00:00:00', 1);
                    INSERT INTO Sites (Id, ClientId, Name, CreatedAt, IsDisabled, LastThroughSeq, ResyncRequested) VALUES ('{b}', 1, 'Later', '2026-11-05 00:00:00', 0, 0, 0);
                    INSERT INTO Sites (Id, ClientId, Name, CreatedAt, IsDisabled, LastThroughSeq, ResyncRequested) VALUES ('{a}', 1, 'First', '2026-11-01 00:00:00', 0, 0, 0);
                    INSERT INTO Sites (Id, ClientId, Name, CreatedAt, IsDisabled, LastThroughSeq, ResyncRequested) VALUES ('{c}', 2, 'Old PC', '2026-11-01 00:00:00', 1, 0, 0);
                    INSERT INTO Sites (Id, ClientId, Name, CreatedAt, IsDisabled, LastThroughSeq, ResyncRequested) VALUES ('{d}', 2, 'New PC', '2026-11-09 00:00:00', 0, 0, 0);
                    INSERT INTO OwnerUsers (Id, ClientId, Email, DisplayName, PasswordHash, IsActive, CreatedAt, Permissions) VALUES (1, 1, 'one@x.test', 'One', 'h', 1, '2026-11-01 00:00:00', 63);
                    INSERT INTO OwnerUsers (Id, ClientId, Email, DisplayName, PasswordHash, IsActive, CreatedAt, Permissions) VALUES (2, 2, 'two@x.test', 'Two', 'h', 1, '2026-11-01 00:00:00', 63);
                    INSERT INTO OwnerUsers (Id, ClientId, Email, DisplayName, PasswordHash, IsActive, CreatedAt, Permissions) VALUES (3, 3, 'three@x.test', 'Three', 'h', 1, '2026-11-01 00:00:00', 63);
                    """);
                await db.Database.MigrateAsync();
            }
            await using (var db = new ControlDbContext(options))
            {
                var numbers = await db.Sites.ToDictionaryAsync(s => s.Id.ToString().ToUpperInvariant(), s => s.BranchNumber);
                Assert.Equal((1, 2, 1, 2), (numbers[a], numbers[b], numbers[c], numbers[d]));
                Assert.Equal(new[] { 2, 2, 0 }, await db.Clients.OrderBy(x => x.Id).Select(x => x.LastBranchNumber).ToArrayAsync());
                // Each login stays with the branch it opened before (the oldest enabled one); nobody became an admin.
                var logins = await db.OwnerUsers.OrderBy(o => o.Id).ToListAsync();
                Assert.Equal(Guid.Parse(a), logins[0].SiteId);
                Assert.Equal(Guid.Parse(d), logins[1].SiteId);
                Assert.Null(logins[2].SiteId);
                Assert.All(logins, o => Assert.False(o.IsAdmin));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            try { File.Delete(path); } catch (IOException) { }
        }
    }

    // ---- branch codes ----

    [Fact]
    public async Task Each_branch_pc_hears_its_code_on_its_check_in_and_the_first_branch_has_none()
    {
        using var shop = await TwoBranchesAsync();
        var one = await _cloud.DeviceClient(shop.One.Token).GetFromJsonAsync<SyncPing>("api/sync/ping", SyncWire.Json);
        var two = await _cloud.DeviceClient(shop.Two.Token).GetFromJsonAsync<SyncPing>("api/sync/ping", SyncWire.Json);
        Assert.Null(one!.BranchCode);
        Assert.Equal("B2", two!.BranchCode);
    }

    [Fact]
    public void Branch_codes_follow_the_branch_number()
    {
        Assert.Null(OwnerBranches.Code(1));
        Assert.Equal("B2", OwnerBranches.Code(2));
        Assert.Equal("B12", OwnerBranches.Code(12));
    }
}
