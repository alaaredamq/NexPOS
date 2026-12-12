using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Cloud.Data;
using Cloud.Services;
using Cloud.Tests.Support;
using Microsoft.EntityFrameworkCore;
using Sync;
using Xunit;

namespace Cloud.Tests;

/// <summary>
/// Phone logins made on the shop PC, whose password also opens the shop's data so the phone needs no recovery code
/// (<see cref="LoginKey"/>, <see cref="PhoneLogins"/>, <c>/api/sync/phone-logins</c>, <c>/owner/v1/auth/prelogin</c>).
/// The point of the design is that the cloud never sees the password and cannot open the locked key; several tests check exactly that.
/// </summary>
public class PasswordUnlockTests : IClassFixture<CloudFactory>
{
    private const int FastIterations = LoginKey.MinIterations;
    private const string Password = "Correct horse 42";
    private readonly CloudFactory _cloud;

    public PasswordUnlockTests(CloudFactory cloud) => _cloud = cloud;

    // The same numbers are checked by mobile/test/login_key_test.dart and the owner website's test, so all three agree on the format.
    internal static class Vector
    {
        public const string Password = "Correct horse 42 ☕";
        public const string Key = "bA1VKe36A3wB6xWiU8Y5ys+stOfkp0ibrS9LYyYT3eQ=";
        public const string Salt = "J2O79RBLqeC+o4VgZkzE4Q==";
        public const int Iterations = 100_000;
        public const string Proof = "YgtGFNXUrzBuKQaTBFtmKmnXb2R77yTH3S7hpLBxj68=";
        public const string Wrapped = "e1.uy3277J+V8th3RPyDA0v7Rq+jLrmgD7hxy1hiZapmLVxB15w6IhngPnGIzKjyrgXBRQoDlYokZcIpV2N";
    }

    // ---- the scheme ----

    [Fact]
    public void The_fixed_vector_opens_and_gives_the_same_proof()
    {
        Assert.Equal(Vector.Proof, LoginKey.Proof(Vector.Password, Vector.Salt, Vector.Iterations));
        Assert.Equal(Vector.Key, LoginKey.Unlock(Vector.Wrapped, Vector.Password, Vector.Salt, Vector.Iterations).ToBase64());
        Assert.True(LoginKey.IsWellFormed(Vector.Salt, Vector.Iterations, Vector.Proof, Vector.Wrapped));
    }

    [Fact]
    public void A_wrong_password_does_not_open_the_key_and_the_proof_is_not_the_wrapping_key()
    {
        var key = DataKey.Generate();
        var locked = LoginKey.Lock(key, Password, FastIterations);
        Assert.Equal(key.ToBase64(), LoginKey.Unlock(locked.WrappedKey, Password, locked.Salt, FastIterations).ToBase64());
        Assert.ThrowsAny<CryptographicException>(() => LoginKey.Unlock(locked.WrappedKey, Password + "!", locked.Salt, FastIterations));

        // What the cloud stores (the proof) must not open the key either.
        var wrongKey = new RowCipherProbe(Convert.FromBase64String(locked.Proof));
        Assert.False(wrongKey.Opens(locked.WrappedKey));

        // A fresh salt each time: the same password locks differently.
        Assert.NotEqual(locked.Salt, LoginKey.Lock(key, Password, FastIterations).Salt);
    }

    [Theory]
    [InlineData(1000)]       // too few rounds: easy to guess
    [InlineData(10_000_000)] // too many: a phone would hang
    public void Iteration_counts_outside_the_limits_are_refused(int iterations)
        => Assert.False(LoginKey.IsWellFormed(Vector.Salt, iterations, Vector.Proof, Vector.Wrapped));

    [Fact]
    public void Malformed_pieces_are_refused()
    {
        Assert.False(LoginKey.IsWellFormed("short", Vector.Iterations, Vector.Proof, Vector.Wrapped));
        Assert.False(LoginKey.IsWellFormed(Vector.Salt, Vector.Iterations, "bm90IDMyIGJ5dGVz", Vector.Wrapped));
        Assert.False(LoginKey.IsWellFormed(Vector.Salt, Vector.Iterations, Vector.Proof, "e1.AAAA"));
        Assert.False(LoginKey.IsWellFormed(Vector.Salt, Vector.Iterations, Vector.Proof, null));
    }

    /// <summary>Tries a 32-byte key against a sealed blob without going through LoginKey (RowCipher's constructor is internal).</summary>
    private sealed class RowCipherProbe(byte[] key)
    {
        public bool Opens(string blob)
        {
            var packed = Convert.FromBase64String(blob[RowCipher.Prefix.Length..]);
            var plain = new byte[packed.Length - 28];
            try
            {
                using var aes = new AesGcm(key, 16);
                aes.Decrypt(packed.AsSpan(0, 12), packed.AsSpan(12, plain.Length), packed.AsSpan(packed.Length - 16), plain,
                    "login-key\nshop"u8);
                return true;
            }
            catch (CryptographicException) { return false; }
        }
    }

    // ---- shop PC -> cloud -> phone ----

    private sealed class ShopPc : IDisposable
    {
        public required string Folder { get; init; }
        public required DataKey Key { get; init; }
        public required PhoneLogins Logins { get; init; }
        public void Dispose() { try { Directory.Delete(Folder, true); } catch (IOException) { } }
    }

    private sealed class ToCloud(CloudFactory cloud) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(cloud.Server.CreateHandler(), disposeHandler: true);
    }

    private ShopPc StartShopPc(SeededSite site, bool connected = true)
    {
        var folder = Path.Combine(Path.GetTempPath(), "coduo-logins-" + Guid.NewGuid().ToString("N"));
        var store = new OnlineSettingsStore(Path.Combine(folder, "online.json"), new OnlineSettings());
        var key = DataKey.Generate();
        store.Save(new OnlineSettings
        {
            Enabled = connected, CloudUrl = "http://localhost", DeviceToken = site.Token, DataKeyBase64 = key.ToBase64(),
        });
        return new ShopPc { Folder = folder, Key = key, Logins = new PhoneLogins(store, new ToCloud(_cloud), FastIterations) };
    }

    private static string Unique(string prefix) => $"{prefix}-{Guid.NewGuid():N}@shop.example";

    /// <summary>What the phone app does: ask how to stretch, stretch, send the proof, open the locked key that comes back.</summary>
    private async Task<(HttpResponseMessage Response, JsonElement Body, DataKey? Key)> PhoneSignInAsync(string signIn, string password)
    {
        var http = _cloud.CreateClient();
        var pre = await ConsoleApi.JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/prelogin", new { email = signIn }));
        if (pre.GetProperty("kdf").GetString() != LoginKey.Kdf)
        {
            var plain = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = signIn, password });
            return (plain, await plain.Content.ReadFromJsonAsync<JsonElement>(), null);
        }

        var salt = pre.GetProperty("salt").GetString()!;
        var iterations = pre.GetProperty("iterations").GetInt32();
        var response = await http.PostAsJsonAsync("/owner/v1/auth/login",
            new { email = signIn, proof = LoginKey.Proof(password, salt, iterations) });
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        DataKey? key = null;
        if (response.IsSuccessStatusCode && body.GetProperty("wrappedKey").GetString() is { } wrapped)
            key = LoginKey.Unlock(wrapped, password, salt, iterations);
        return (response, body, key);
    }

    [Fact]
    public async Task A_login_made_on_the_shop_PC_signs_in_with_the_password_and_opens_the_shop_key()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var signIn = Unique("owner");

        var made = await pc.Logins.AddAsync(signIn, "Layla", "owner", Password, default);
        Assert.True(made.UnlocksWithPassword);
        Assert.Equal("owner", made.Role);

        var (response, body, key) = await PhoneSignInAsync(signIn, Password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("password", body.GetProperty("unlock").GetString());
        Assert.Equal(pc.Key.ToBase64(), key!.ToBase64());

        // The signed-in phone says so too, for a phone that restarts and wants to know how to unlock again.
        var phone = _cloud.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        Assert.Equal("password", (await phone.GetFromJsonAsync<JsonElement>("/owner/v1/me")).GetProperty("unlock").GetString());
    }

    [Fact]
    public async Task The_cloud_never_holds_the_password_nor_anything_that_opens_the_key()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var signIn = Unique("secret");
        await pc.Logins.AddAsync(signIn, null, "owner", Password, default);

        var stored = await _cloud.WithControlDbAsync(db => db.OwnerUsers.AsNoTracking().SingleAsync(u => u.Email == signIn));
        Assert.DoesNotContain(Password, stored.PasswordHash + stored.KeySalt + stored.WrappedKey);
        Assert.False(PasswordHasher.Verify(Password, stored.PasswordHash)); // the hash is of the proof, not of the password
        Assert.True(PasswordHasher.Verify(LoginKey.Proof(Password, stored.KeySalt!, stored.KeyIterations!.Value), stored.PasswordHash));
    }

    [Fact]
    public async Task Sending_the_plain_password_or_a_wrong_one_is_refused_with_the_usual_answer()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var signIn = Unique("plain");
        await pc.Logins.AddAsync(signIn, null, "owner", Password, default);

        var http = _cloud.CreateClient();
        var plain = await http.PostAsJsonAsync("/owner/v1/auth/login", new { email = signIn, password = Password });
        Assert.Equal(HttpStatusCode.Unauthorized, plain.StatusCode);

        var (wrong, _, key) = await PhoneSignInAsync(signIn, Password + "x");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.Null(key);
    }

    [Fact]
    public async Task Prelogin_does_not_tell_an_unknown_name_from_a_real_one()
    {
        var http = _cloud.CreateClient();
        var name = Unique("nobody");
        var first = await ConsoleApi.JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/prelogin", new { email = name }));
        var again = await ConsoleApi.JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/prelogin", new { email = name.ToUpperInvariant() }));
        var other = await ConsoleApi.JsonAsync(await http.PostAsJsonAsync("/owner/v1/auth/prelogin", new { email = Unique("nobody") }));

        Assert.Equal(LoginKey.Kdf, first.GetProperty("kdf").GetString());
        Assert.Equal(LoginKey.DefaultIterations, first.GetProperty("iterations").GetInt32());
        Assert.Equal(16, Convert.FromBase64String(first.GetProperty("salt").GetString()!).Length);
        Assert.Equal(first.GetProperty("salt").GetString(), again.GetProperty("salt").GetString()); // stable, like a real login's
        Assert.NotEqual(first.GetProperty("salt").GetString(), other.GetProperty("salt").GetString());
    }

    [Fact]
    public async Task A_console_login_still_uses_its_password_and_the_recovery_code_until_the_shop_PC_sets_its_password()
    {
        var site = await _cloud.SeedSiteAsync();
        var admin = await ConsoleApi.SignedInAsync(_cloud);
        var signIn = Unique("console");
        var added = await ConsoleApi.JsonAsync(await admin.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{site.ClientId}/logins",
            new { signIn, password = "console-pass-1" }), HttpStatusCode.Created);
        var loginId = added.GetProperty("login").GetProperty("id").GetInt32();

        var (before, beforeBody, noKey) = await PhoneSignInAsync(signIn, "console-pass-1");
        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal("recovery_code", beforeBody.GetProperty("unlock").GetString());
        Assert.Null(noKey);

        using var pc = StartShopPc(site);
        var listed = Assert.Single(await pc.Logins.ListAsync(default), l => l.Id == loginId);
        Assert.False(listed.UnlocksWithPassword);

        var updated = await pc.Logins.SetPasswordAsync(loginId, Password, default);
        Assert.True(updated.UnlocksWithPassword);
        var (after, _, key) = await PhoneSignInAsync(signIn, Password);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
        Assert.Equal(pc.Key.ToBase64(), key!.ToBase64());

        // A reset in the console makes up a password the cloud cannot lock the key with: back to the recovery code.
        var reset = await ConsoleApi.JsonAsync(await admin.PostAsync($"{ConsoleApi.Api}/clients/{site.ClientId}/logins/{loginId}/reset-password", null));
        var (again, againBody, _) = await PhoneSignInAsync(signIn, reset.GetProperty("password").GetString()!);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("recovery_code", againBody.GetProperty("unlock").GetString());
    }

    [Fact]
    public async Task Setting_a_new_password_signs_the_old_phones_out()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var signIn = Unique("signout");
        var made = await pc.Logins.AddAsync(signIn, null, "owner", Password, default);
        var (_, body, _) = await PhoneSignInAsync(signIn, Password);
        var phone = _cloud.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.OK, (await phone.GetAsync("/owner/v1/me")).StatusCode);

        await pc.Logins.SetPasswordAsync(made.Id, "A brand new one", default);

        Assert.Equal(HttpStatusCode.Unauthorized, (await phone.GetAsync("/owner/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PhoneSignInAsync(signIn, Password)).Response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await PhoneSignInAsync(signIn, "A brand new one")).Response.StatusCode);
    }

    [Fact]
    public async Task The_shop_PC_changes_roles_and_removes_logins()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var made = await pc.Logins.AddAsync(Unique("staff"), "Rami", "staff", Password, default);
        Assert.Equal("staff", made.Role);

        Assert.Equal("manager", (await pc.Logins.SetRoleAsync(made.Id, "manager", default)).Role);
        var badRole = await Assert.ThrowsAsync<PhoneLoginException>(() => pc.Logins.SetRoleAsync(made.Id, "boss", default));
        Assert.Equal("bad_role", badRole.Code);

        await pc.Logins.RemoveAsync(made.Id, default);
        Assert.DoesNotContain(await pc.Logins.ListAsync(default), l => l.Id == made.Id);
        var gone = await Assert.ThrowsAsync<PhoneLoginException>(() => pc.Logins.RemoveAsync(made.Id, default));
        Assert.Equal(HttpStatusCode.NotFound, gone.Status);
    }

    [Fact]
    public async Task A_shop_PC_cannot_see_or_touch_another_shops_logins()
    {
        var mine = await _cloud.SeedSiteAsync(clientName: "Mine");
        var theirs = await _cloud.SeedSiteAsync(clientName: "Theirs");
        using var myPc = StartShopPc(mine);
        using var theirPc = StartShopPc(theirs);
        var their = await theirPc.Logins.AddAsync(Unique("theirs"), null, "owner", Password, default);

        Assert.DoesNotContain(await myPc.Logins.ListAsync(default), l => l.Id == their.Id);
        foreach (var attempt in new Func<Task>[]
                 {
                     () => myPc.Logins.SetPasswordAsync(their.Id, "taken over!", default),
                     () => myPc.Logins.SetRoleAsync(their.Id, "staff", default),
                     () => myPc.Logins.RemoveAsync(their.Id, default),
                 })
            Assert.Equal(HttpStatusCode.NotFound, (await Assert.ThrowsAsync<PhoneLoginException>(attempt)).Status);

        Assert.Equal(HttpStatusCode.OK, (await PhoneSignInAsync(their.SignIn, Password)).Response.StatusCode);
    }

    [Fact]
    public async Task Refusals_come_back_with_their_codes()
    {
        var site = await _cloud.SeedSiteAsync();
        using var pc = StartShopPc(site);
        var signIn = Unique("dupe");
        await pc.Logins.AddAsync(signIn, null, "owner", Password, default);

        Assert.Equal("sign_in_taken", (await Assert.ThrowsAsync<PhoneLoginException>(() => pc.Logins.AddAsync(signIn, null, "owner", Password, default))).Code);
        Assert.Equal("bad_sign_in", (await Assert.ThrowsAsync<PhoneLoginException>(() => pc.Logins.AddAsync("x", null, "owner", Password, default))).Code);
        Assert.Equal(PhoneLoginCodes.WeakPassword, (await Assert.ThrowsAsync<PhoneLoginException>(() => pc.Logins.AddAsync(Unique("weak"), null, "owner", "short", default))).Code);

        using var offline = StartShopPc(site, connected: false);
        Assert.Equal(PhoneLoginCodes.NotConnected, (await Assert.ThrowsAsync<PhoneLoginException>(() => offline.Logins.ListAsync(default))).Code);
    }

    [Fact]
    public async Task The_cloud_refuses_a_locked_key_that_is_not_well_formed()
    {
        var site = await _cloud.SeedSiteAsync();
        var http = _cloud.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", site.Token);
        var weak = await http.PostAsJsonAsync("/api/sync/phone-logins", new PhoneLoginCreateRequest(
            Unique("weak"), null, "owner", Vector.Salt, 1000, Vector.Proof, Vector.Wrapped), SyncWire.Json);
        Assert.Equal(HttpStatusCode.BadRequest, weak.StatusCode);
        Assert.Equal("bad_key", (await weak.Content.ReadFromJsonAsync<SyncError>(SyncWire.Json))!.Code);

        var noToken = await _cloud.CreateClient().GetAsync("/api/sync/phone-logins");
        Assert.Equal(HttpStatusCode.Unauthorized, noToken.StatusCode);
    }

    // ---- a console login switching itself over from the phone ----

    private async Task<(string SignIn, HttpClient Phone)> ConsoleLoginSignedInAsync(SeededSite site, string password)
    {
        var admin = await ConsoleApi.SignedInAsync(_cloud);
        var signIn = Unique("switch");
        await ConsoleApi.JsonAsync(await admin.PostAsJsonAsync($"{ConsoleApi.Api}/clients/{site.ClientId}/logins",
            new { signIn, password }), HttpStatusCode.Created);
        var (response, body, _) = await PhoneSignInAsync(signIn, password);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("recovery_code", body.GetProperty("unlock").GetString());
        var phone = _cloud.CreateClient();
        phone.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("token").GetString());
        return (signIn, phone);
    }

    private static object SwitchBody(string password, LoginKey.Locked l)
        => new { password, salt = l.Salt, iterations = l.Iterations, proof = l.Proof, wrappedKey = l.WrappedKey };

    [Fact]
    public async Task After_the_recovery_code_the_phone_switches_a_console_login_to_its_password()
    {
        var site = await _cloud.SeedSiteAsync();
        var (signIn, phone) = await ConsoleLoginSignedInAsync(site, "console-pass-1");
        var shopKey = DataKey.Generate(); // what the recovery code opened on the phone
        var locked = LoginKey.Lock(shopKey, "console-pass-1", FastIterations);

        var switched = await phone.PostAsJsonAsync("/owner/v1/auth/password-unlock", SwitchBody("console-pass-1", locked));
        Assert.Equal(HttpStatusCode.OK, switched.StatusCode);

        // The same password now opens the key at sign-in, and only through the proof.
        var (again, body, key) = await PhoneSignInAsync(signIn, "console-pass-1");
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Equal("password", body.GetProperty("unlock").GetString());
        Assert.Equal(shopKey.ToBase64(), key!.ToBase64());

        // The phone that did it stays signed in, and the second time is refused.
        Assert.Equal("password", (await phone.GetFromJsonAsync<JsonElement>("/owner/v1/me")).GetProperty("unlock").GetString());
        var twice = await phone.PostAsJsonAsync("/owner/v1/auth/password-unlock", SwitchBody("console-pass-1", locked));
        Assert.Equal(HttpStatusCode.Conflict, twice.StatusCode);
        Assert.Equal("already_password", (await twice.Content.ReadFromJsonAsync<SyncError>(SyncWire.Json))!.Code);
    }

    [Fact]
    public async Task Switching_needs_the_logins_own_password_a_matching_proof_and_a_session()
    {
        var site = await _cloud.SeedSiteAsync();
        var (signIn, phone) = await ConsoleLoginSignedInAsync(site, "console-pass-2");
        var key = DataKey.Generate();

        // A stolen session alone cannot point the login at a password of its own.
        var other = LoginKey.Lock(key, "attacker-pass", FastIterations);
        var wrong = await phone.PostAsJsonAsync("/owner/v1/auth/password-unlock", SwitchBody("attacker-pass", other));
        Assert.Equal(HttpStatusCode.Forbidden, wrong.StatusCode);
        Assert.Equal("wrong_password", (await wrong.Content.ReadFromJsonAsync<SyncError>(SyncWire.Json))!.Code);

        // The right password with a proof it does not make (a broken app) would leave a login nobody can sign in to.
        var mismatched = await phone.PostAsJsonAsync("/owner/v1/auth/password-unlock", SwitchBody("console-pass-2", other));
        Assert.Equal(HttpStatusCode.BadRequest, mismatched.StatusCode);
        Assert.Equal("bad_proof", (await mismatched.Content.ReadFromJsonAsync<SyncError>(SyncWire.Json))!.Code);

        var weak = LoginKey.Lock(key, "console-pass-2", FastIterations) with { Iterations = 1000 };
        var malformed = await phone.PostAsJsonAsync("/owner/v1/auth/password-unlock", SwitchBody("console-pass-2", weak));
        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);

        var anonymous = await _cloud.CreateClient().PostAsJsonAsync("/owner/v1/auth/password-unlock",
            SwitchBody("console-pass-2", LoginKey.Lock(key, "console-pass-2", FastIterations)));
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        // None of that changed the login.
        var (still, body, _) = await PhoneSignInAsync(signIn, "console-pass-2");
        Assert.Equal(HttpStatusCode.OK, still.StatusCode);
        Assert.Equal("recovery_code", body.GetProperty("unlock").GetString());
    }
}
