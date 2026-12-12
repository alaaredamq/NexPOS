using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Sync;
using Web.Api.Infrastructure;
using Web.Api.Online.Contracts;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Online;

/// <summary>
/// Settings &gt; Online: connect this till to Coduo POS Online with a link from the provider, see how it is doing, disconnect.
/// Needs <c>Settings.Manage</c>, like the other settings tabs.
/// <para>
/// Deliberately not behind <c>[RequireSalesLicense]</c>, and nothing here is on the selling path: Online is an add-on service,
/// and the till keeps selling whatever state it is in.
/// </para>
/// </summary>
[Route("api/v1/online")]
[RequirePermission(PermissionHelper.Permissions.Settings_Manage)]
public sealed class OnlineController : ApiControllerBase
{
    private readonly IOnlineApiService _online;
    private readonly IPhoneLogins _logins;

    public OnlineController(IOnlineApiService online, IPhoneLogins logins)
    {
        _online = online;
        _logins = logins;
    }

    /// <summary>Connection state and the result of the last synchronisation.</summary>
    [HttpGet]
    [ProducesResponseType<OnlineStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getOnlineStatus")]
    public OnlineStatusDto Get() => _online.Get();

    /// <summary>
    /// Connects with the provider's link and starts syncing at once (no restart). A refused link answers 400 with a stable code:
    /// <c>enroll_link_invalid</c>, <c>cloud_insecure_url</c>, <c>cloud_other_server</c>, <c>enroll_code_invalid</c>, <c>enroll_code_expired</c>, <c>enroll_code_used</c>,
    /// <c>site_disabled</c>, <c>rate_limited</c>; <c>cloud_unreachable</c> answers 502. Nothing changes on failure.
    /// </summary>
    [HttpPost("connect")]
    [RequestSizeLimit(16 * 1024)]
    [ProducesResponseType<OnlineStatusDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status502BadGateway, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "connectOnline")]
    public async Task<ActionResult<OnlineStatusDto>> Connect(OnlineConnectRequest request, CancellationToken ct)
    {
        try
        {
            return await _online.ConnectAsync(request.Link, ct);
        }
        catch (OnlineConnectException ex)
        {
            var status = ex.Code is OnlineConnectCodes.Unreachable or OnlineConnectCodes.CloudError
                ? StatusCodes.Status502BadGateway
                : StatusCodes.Status400BadRequest;
            return Failure(status, ex.Code, ex.Message);
        }
    }

    /// <summary>Stops syncing and forgets the credential. Nothing on this till is deleted.</summary>
    [HttpPost("disconnect")]
    [ProducesResponseType<OnlineStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "disconnectOnline")]
    public async Task<OnlineStatusDto> Disconnect(CancellationToken ct) => await _online.DisconnectAsync(ct);

    /// <summary>
    /// The recovery code for the shop's end-to-end encryption key. The owner prints or writes it down and keeps it safe: if this PC is
    /// lost, it is the only way to read the cloud copy again, and nobody else (the provider included) can produce it.
    /// 404 until the till has connected once.
    /// </summary>
    [HttpGet("recovery-code")]
    [ProducesResponseType<RecoveryCodeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getOnlineRecoveryCode")]
    public ActionResult<RecoveryCodeDto> GetRecoveryCode()
    {
        var code = _online.GetRecoveryCode();
        Response.Headers.CacheControl = "no-store";
        return code is null
            ? Failure(StatusCodes.Status404NotFound, "no_recovery_code", "Connect this till to Coduo POS Online first.")
            : new RecoveryCodeDto { Code = code };
    }

    /// <summary>Asks the background sync to run now rather than at its next turn. Returns the state as it is; poll <c>GET</c> for the outcome.</summary>
    [HttpPost("sync-now")]
    [ProducesResponseType<OnlineStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "syncOnlineNow")]
    public OnlineStatusDto SyncNow() => _online.SyncNow();

    // ---- phone logins ----
    // Made here because only this PC holds the shop key: a password set here also opens the shop's data on the phone, so the phone asks
    // for nothing else. The password never leaves this PC. Refusals: weak_password, bad_sign_in, sign_in_taken, bad_role (400),
    // not_found (404), not_connected (409), cloud_unreachable / cloud_error (502).

    /// <summary>The shop's phone logins, as the cloud has them.</summary>
    [HttpGet("phone-logins")]
    [ProducesResponseType<List<PhoneLoginDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listPhoneLogins")]
    public Task<ActionResult<List<PhoneLoginDto>>> ListPhoneLogins(CancellationToken ct)
        => Run(async () => (await _logins.ListAsync(ct)).Select(ToDto).ToList());

    /// <summary>Adds a login whose password also unlocks the shop's data on the phone.</summary>
    [HttpPost("phone-logins")]
    [ProducesResponseType<PhoneLoginDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addPhoneLogin")]
    public Task<ActionResult<PhoneLoginDto>> AddPhoneLogin(AddPhoneLoginRequest request, CancellationToken ct)
        => Run(async () => ToDto(await _logins.AddAsync(request.SignIn, request.DisplayName, request.Role, request.Password, ct)));

    /// <summary>Sets a new password and signs the login's phones out. A provider-made login then needs no recovery code either.</summary>
    [HttpPut("phone-logins/{id:int}/password")]
    [ProducesResponseType<PhoneLoginDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setPhoneLoginPassword")]
    public Task<ActionResult<PhoneLoginDto>> SetPhoneLoginPassword(int id, SetPhoneLoginPasswordRequest request, CancellationToken ct)
        => Run(async () => ToDto(await _logins.SetPasswordAsync(id, request.Password, ct)));

    [HttpPut("phone-logins/{id:int}/role")]
    [ProducesResponseType<PhoneLoginDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setPhoneLoginRole")]
    public Task<ActionResult<PhoneLoginDto>> SetPhoneLoginRole(int id, SetPhoneLoginRoleRequest request, CancellationToken ct)
        => Run(async () => ToDto(await _logins.SetRoleAsync(id, request.Role, ct)));

    /// <summary>Removes the login and signs its phones out.</summary>
    [HttpDelete("phone-logins/{id:int}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removePhoneLogin")]
    public async Task<IActionResult> RemovePhoneLogin(int id, CancellationToken ct)
    {
        try
        {
            await _logins.RemoveAsync(id, ct);
            return NoContent();
        }
        catch (PhoneLoginException ex)
        {
            return Refused(ex);
        }
    }

    private async Task<ActionResult<T>> Run<T>(Func<Task<T>> action)
    {
        try { return await action(); }
        catch (PhoneLoginException ex) { return Refused(ex); }
    }

    private ObjectResult Refused(PhoneLoginException ex)
    {
        var status = ex.Code switch
        {
            PhoneLoginCodes.NotConnected or PhoneLoginCodes.NoKey => StatusCodes.Status409Conflict,
            PhoneLoginCodes.Unreachable or PhoneLoginCodes.CloudError => StatusCodes.Status502BadGateway,
            _ when ex.Status == System.Net.HttpStatusCode.NotFound => StatusCodes.Status404NotFound,
            // The cloud no longer accepts this PC's token: say so as a gateway problem, not as the user's sign-in failing.
            _ when ex.Status is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => StatusCodes.Status502BadGateway,
            _ => StatusCodes.Status400BadRequest,
        };
        return Failure(status, ex.Code, ex.Message);
    }

    private static PhoneLoginDto ToDto(PhoneLoginView v) => new()
    {
        Id = v.Id, SignIn = v.SignIn, DisplayName = v.DisplayName, Role = v.Role, IsActive = v.IsActive,
        UnlocksWithPassword = v.UnlocksWithPassword, CreatedAtUtc = v.CreatedAtUtc, LastSignInAtUtc = v.LastSignInAtUtc,
    };
}
