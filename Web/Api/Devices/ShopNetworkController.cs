using Core.Auditing;
using Core.Entities.Logging;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Devices.Contracts;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.ExtraPc;
using Web.Helpers;
using Web.ShopNetwork;

namespace Web.Api.Devices;

/// <summary>The main PC's "other PCs may connect" switch, and turning this PC into an extra one. Both belong to the PC itself, so only its own screen may do them.</summary>
[Route("api/v1/shop-network")]
[RequirePermission(PermissionHelper.Permissions.License_Manage)]
public sealed class ShopNetworkController(ShopNetworkSwitch network, IAuditTrail audit, IHostApplicationLifetime lifetime, IStringLocalizer<SharedResource> text) : ApiControllerBase
{
    private ObjectResult MainPcOnly() => Failure(StatusCodes.Status403Forbidden, ApiCodes.MainPcOnly, text["Pc_MainPcOnly"].Value);

    [HttpGet]
    [ProducesResponseType<ShopNetworkDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getShopNetwork")]
    public ShopNetworkDto Get() => new()
    {
        Enabled = network.Enabled,
        FirewallOpen = !network.Enabled || network.FirewallOpen,
        ComputerName = Environment.MachineName,
        Addresses = ShopAddresses.OfThisPc(),
    };

    /// <summary>
    /// Turns it on or off. On asks Windows for permission at this PC. 409 <c>firewall_refused</c> when that was not given,
    /// 409 <c>port_taken</c> when another program uses the port.
    /// </summary>
    [HttpPut]
    [ProducesResponseType<ShopNetworkDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status403Forbidden, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "setShopNetwork")]
    public async Task<ActionResult<ShopNetworkDto>> Set(ShopNetworkRequest request, CancellationToken ct)
    {
        if (!CurrentPc.IsMainPc(HttpContext)) return MainPcOnly();

        if (!request.Enabled)
        {
            network.Close();
            audit.LogBusiness(AuditActions.ShopNetworkClosed, "Other PCs can no longer connect to this PC", "License");
            return Get();
        }

        switch (await network.OpenAsync(ct))
        {
            case OpenShopNetworkOutcome.FirewallRefused:
                return ConflictFailure(ApiCodes.FirewallRefused, text["Pc_FirewallRefused"].Value);
            case OpenShopNetworkOutcome.PortTaken:
                return ConflictFailure(ApiCodes.PortTaken, text["Pc_PortTaken", network.Port].Value);
            default:
                audit.LogBusiness(AuditActions.ShopNetworkOpened, "Other PCs of the shop may now connect to this PC", "License");
                return Get();
        }
    }

    /// <summary>
    /// Makes this PC an extra one: the app restarts on the "connect to the main PC" screen. Its own database stays on it, untouched, and is
    /// used again if it goes back to being a main PC.
    /// </summary>
    [HttpPost("become-extra")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status403Forbidden, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "becomeExtraPc")]
    public IActionResult BecomeExtra([FromServices] ThisPc thisPc)
    {
        if (!CurrentPc.IsMainPc(HttpContext)) return MainPcOnly();
        thisPc.BecomeExtra();
        Response.OnCompleted(() =>
        {
            Environment.ExitCode = ThisPc.RestartExitCode;
            lifetime.StopApplication();
            return Task.CompletedTask;
        });
        return NoContent();
    }
}
