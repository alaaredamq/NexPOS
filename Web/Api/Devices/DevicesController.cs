using Application.DTOs.Licensing;
using Application.IServices.Licensing;
using Core.Auditing;
using Core.Entities.Logging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Devices.Contracts;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;
using Web.ShopNetwork;

namespace Web.Api.Devices;

/// <summary>
/// The PCs that may work through this main PC, behind a licence for several. An administrator (<c>License.Manage</c>) adds a PC and gets a
/// one-time code; Coduo POS on that PC asks for the code on its first start and connects (<see cref="ShopNetworkGate"/>). The main PC itself
/// is always the first seat and is never listed. Seats are decided here, offline, from the signed key.
/// <para>
/// Not behind <c>[RequireSalesLicense]</c>: pairing a till is what makes it able to sell, and the administrator must be able to manage
/// seats while selling is stopped.
/// </para>
/// </summary>
[Route("api/v1/devices")]
public sealed class DevicesController : ApiControllerBase
{
    private readonly ITillDeviceService _tills;
    private readonly PcSeats _seats;
    private readonly IAuditTrail _audit;
    private readonly IStringLocalizer<SharedResource> _text;

    public DevicesController(ITillDeviceService tills, PcSeats seats, IAuditTrail audit, IStringLocalizer<SharedResource> text)
    {
        _tills = tills;
        _seats = seats;
        _audit = audit;
        _text = text;
    }

    /// <summary>The package and its tills.</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.License_Manage)]
    [ProducesResponseType<TillSeatsDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getTillSeats")]
    public async Task<TillSeatsDto> Get(CancellationToken ct) => ToDto(await _tills.GetSeatsAsync(ct));

    /// <summary>
    /// Adds a till: reserves a seat and returns the pairing code (shown once). 409 <c>seats_full</c> when every PC of the package is in
    /// use; 403 <c>license_sales_stopped</c> while the licence is not active.
    /// </summary>
    [HttpPost("pairing-codes")]
    [RequirePermission(PermissionHelper.Permissions.License_Manage)]
    [ProducesResponseType<PairingCodeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createTillPairingCode")]
    public async Task<ActionResult<PairingCodeDto>> CreatePairingCode(PairingCodeRequest request, CancellationToken ct)
    {
        var result = await _tills.IssuePairingCodeAsync(request.Name, ct);
        return result.Outcome switch
        {
            IssuePairingOutcome.Success => new PairingCodeDto { DeviceId = result.DeviceId!.Value, Code = result.Code!, ExpiresAt = result.ExpiresAt!.Value },
            IssuePairingOutcome.SeatsFull => ConflictFailure(ApiCodes.SeatsFull, _text["License_SeatsFull"].Value),
            IssuePairingOutcome.LicenseInactive => Failure(StatusCodes.Status403Forbidden, ApiCodes.LicenseSalesStopped, _text["License_SalesStopped"].Value),
            _ => ValidationFailure("name", _text["Api_ValidationFailed"].Value),
        };
    }

    /// <summary>Removes a till (or cancels an unused code) and frees its seat. The till is refused from its next request on.</summary>
    [HttpDelete("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.License_Manage)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "removeTill")]
    public async Task<IActionResult> Remove(int id, CancellationToken ct)
    {
        var name = (await _tills.GetSeatsAsync(ct)).Devices.FirstOrDefault(d => d.Id == id)?.Name;
        if (!await _tills.RevokeAsync(id, ct)) return Failure(StatusCodes.Status404NotFound, ApiCodes.NotFound);
        _seats.Forget();
        _audit.LogBusiness(AuditActions.PcRemoved, $"PC \"{name}\" was removed and can no longer connect", "License");
        return NoContent();
    }

    /// <summary>Which of the shop's PCs this is.</summary>
    [HttpGet("me")]
    [AnySignedInUser]
    [ProducesResponseType<DeviceStatusDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getDeviceStatus")]
    public DeviceStatusDto Me() => new() { IsServer = CurrentPc.IsMainPc(HttpContext), Name = CurrentPc.NameOf(HttpContext) };

    private static TillSeatsDto ToDto(TillSeatsInfo info) => new()
    {
        Seats = info.Seats,
        TillSeats = info.TillSeats == int.MaxValue ? null : info.TillSeats,
        Used = info.Used,
        Enforced = info.Enforced,
        Devices = info.Devices.Select(d => new TillDeviceDto
        {
            Id = d.Id,
            Name = d.Name,
            State = d.State.ToString(),
            CreatedAt = d.CreatedAt,
            PairedAt = d.PairedAt,
            LastSeenAt = d.LastSeenAt,
            PairingExpiresAt = d.PairingExpiresAt,
            Overflow = d.Overflow,
        }).ToList(),
    };
}
