using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace Sync;

/// <summary>A phone-login change was refused or could not be made. <see cref="Code"/> is stable for the screen.</summary>
public sealed class PhoneLoginException(string code, string message, HttpStatusCode? status = null) : Exception(message)
{
    public string Code { get; } = code;
    /// <summary>The cloud's answer when it refused (400, 404 ...); null when it was refused here or the cloud was not reached.</summary>
    public HttpStatusCode? Status { get; } = status;
}

public static class PhoneLoginCodes
{
    public const string NotConnected = "not_connected";
    public const string WeakPassword = "weak_password";
    public const string NoKey = "no_key";
    public const string Unreachable = "cloud_unreachable";
    public const string CloudError = "cloud_error";
}

public interface IPhoneLogins
{
    Task<IReadOnlyList<PhoneLoginView>> ListAsync(CancellationToken ct);

    /// <summary>Adds a login whose password also opens the shop's data. The password stays on this PC.</summary>
    Task<PhoneLoginView> AddAsync(string signIn, string? displayName, string role, string password, CancellationToken ct);

    /// <summary>Sets a new password (signs the login's phones out). A login made in the console stops needing the recovery code.</summary>
    Task<PhoneLoginView> SetPasswordAsync(int id, string password, CancellationToken ct);

    Task<PhoneLoginView> SetRoleAsync(int id, string role, CancellationToken ct);

    Task RemoveAsync(int id, CancellationToken ct);
}

/// <summary>
/// Settings &gt; Online &gt; Phone logins: the shop PC is the only place that holds the shop key, so it is where a login's password is
/// tied to the key (<see cref="LoginKey.Lock"/>). What it sends the cloud is the salt, the proof and the locked key.
/// </summary>
public sealed class PhoneLogins(OnlineSettingsStore store, IHttpClientFactory httpFactory, int iterations = LoginKey.DefaultIterations)
    : IPhoneLogins
{
    private const string Route = "api/sync/phone-logins";

    public async Task<IReadOnlyList<PhoneLoginView>> ListAsync(CancellationToken ct)
        => await SendAsync<List<PhoneLoginView>>(http => http.GetAsync(Route, ct), ct) ?? [];

    public async Task<PhoneLoginView> AddAsync(string signIn, string? displayName, string role, string password, CancellationToken ct)
    {
        var locked = await LockAsync(password);
        var body = new PhoneLoginCreateRequest(signIn.Trim(), displayName?.Trim(), role, locked.Salt, locked.Iterations, locked.Proof, locked.WrappedKey);
        return (await SendAsync<PhoneLoginView>(http => http.PostAsJsonAsync(Route, body, SyncWire.Json, ct), ct))!;
    }

    public async Task<PhoneLoginView> SetPasswordAsync(int id, string password, CancellationToken ct)
    {
        var locked = await LockAsync(password);
        var body = new PhoneLoginPasswordRequest(locked.Salt, locked.Iterations, locked.Proof, locked.WrappedKey);
        return (await SendAsync<PhoneLoginView>(http => http.PutAsJsonAsync($"{Route}/{id}/password", body, SyncWire.Json, ct), ct))!;
    }

    public async Task<PhoneLoginView> SetRoleAsync(int id, string role, CancellationToken ct)
        => (await SendAsync<PhoneLoginView>(http => http.PutAsJsonAsync($"{Route}/{id}/role", new PhoneLoginRoleRequest(role), SyncWire.Json, ct), ct))!;

    public Task RemoveAsync(int id, CancellationToken ct)
        => SendAsync<object>(http => http.DeleteAsync($"{Route}/{id}", ct), ct);

    /// <summary>The stretching takes a moment on purpose (it is what slows down guessing), so it runs off the request thread.</summary>
    private Task<LoginKey.Locked> LockAsync(string? password)
    {
        if (password is null || password.Length < LoginKey.MinPasswordLength || password.Length > LoginKey.MaxPasswordLength)
            throw new PhoneLoginException(PhoneLoginCodes.WeakPassword,
                $"The password needs {LoginKey.MinPasswordLength} to {LoginKey.MaxPasswordLength} characters.");
        var settings = Connected();
        DataKey key;
        try { key = DataKey.FromBase64(settings.DataKeyBase64); }
        catch (Exception ex) when (ex is FormatException or ArgumentException)
        {
            throw new PhoneLoginException(PhoneLoginCodes.NoKey, "This PC has no shop key yet. Connect it to Coduo POS Online first.");
        }
        return Task.Run(() => LoginKey.Lock(key, password, iterations));
    }

    private OnlineSettings Connected()
    {
        var s = store.Current;
        if (!s.Enabled || !s.IsConfigured)
            throw new PhoneLoginException(PhoneLoginCodes.NotConnected, "Connect this PC to Coduo POS Online first.");
        return s;
    }

    private async Task<T?> SendAsync<T>(Func<HttpClient, Task<HttpResponseMessage>> send, CancellationToken ct)
    {
        var settings = Connected();
        using var http = httpFactory.CreateClient(OnlineSyncService.HttpClientName);
        http.BaseAddress = new Uri(settings.CloudUrl.TrimEnd('/') + "/");
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", settings.DeviceToken);
        http.Timeout = TimeSpan.FromSeconds(20);

        HttpResponseMessage response;
        try { response = await send(http); }
        catch (HttpRequestException ex)
        {
            throw new PhoneLoginException(PhoneLoginCodes.Unreachable, $"Could not reach {http.BaseAddress.Host}: {ex.Message}");
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PhoneLoginException(PhoneLoginCodes.Unreachable, $"{http.BaseAddress.Host} did not answer in time.");
        }

        using (response)
        {
            if (response.IsSuccessStatusCode)
                return response.StatusCode == HttpStatusCode.NoContent ? default : await response.Content.ReadFromJsonAsync<T>(SyncWire.Json, ct);

            SyncError? error = null;
            try { error = await response.Content.ReadFromJsonAsync<SyncError>(SyncWire.Json, ct); } catch { /* not JSON */ }
            throw new PhoneLoginException(
                error?.Code ?? PhoneLoginCodes.CloudError,
                error?.Message ?? $"The cloud answered {(int)response.StatusCode}.",
                response.StatusCode);
        }
    }
}
