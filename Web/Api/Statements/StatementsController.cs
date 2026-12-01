using Core.Time;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Api.Statements.Contracts;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Statements;

/// <summary>
/// Statements of account, each as JSON, an A4 PDF and a receipt-printer slip. <c>from</c> / <c>to</c> are local days (<c>yyyy-MM-dd</c>,
/// both included); no <c>from</c> starts at the first entry, no <c>to</c> ends today. 400 when <c>to</c> is before <c>from</c>; 404 for an
/// unknown customer or supplier.
/// </summary>
public abstract class StatementControllerBase : ApiControllerBase
{
    private readonly IStatementApiService _statements;
    private readonly IStringLocalizer<SharedResource> _text;

    protected StatementControllerBase(IStatementApiService statements, IStringLocalizer<SharedResource> text)
    {
        _statements = statements;
        _text = text;
    }

    protected async Task<ActionResult<StatementDto>> Get(StatementParty party, int id, DateOnly? from, DateOnly? to)
    {
        var day = LastDay(to);
        if (Backwards(from, day) is { } bad) return bad;
        return await _statements.GetAsync(party, id, from, day) is { } statement ? statement : NotFound();
    }

    protected async Task<IActionResult> Pdf(StatementParty party, int id, DateOnly? from, DateOnly? to)
    {
        var day = LastDay(to);
        if (Backwards(from, day) is { } bad) return bad;
        if (await _statements.PdfAsync(party, id, from, day) is not { } file) return NotFound();
        return File(file.Pdf, "application/pdf", file.FileName);
    }

    protected async Task<ActionResult<StatementPrintResultDto>> Print(StatementParty party, int id, DateOnly? from, DateOnly? to)
    {
        var day = LastDay(to);
        if (Backwards(from, day) is { } bad) return bad;
        return await _statements.PrintAsync(party, id, from, day) is { } result ? result : NotFound();
    }

    private static DateOnly LastDay(DateOnly? to) => to ?? DateOnly.FromDateTime(DateTime.UtcNow.UtcToLocal());

    private ObjectResult? Backwards(DateOnly? from, DateOnly to)
        => from is { } first && to < first ? ValidationFailure("to", _text["Rep_RangeBackwards"].Value) : null;
}

/// <summary>A customer's statement of account: what they owed at the start of the period, every sale and payment, what they owe at its end.</summary>
[Route("api/v1/customers")]
public sealed class CustomerStatementsController : StatementControllerBase
{
    public CustomerStatementsController(IStatementApiService statements, IStringLocalizer<SharedResource> text) : base(statements, text)
    {
    }

    /// <summary>A customer's statement of account for the period.</summary>
    [HttpGet("{id:int}/statement")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<StatementDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCustomerStatement")]
    public Task<ActionResult<StatementDto>> Statement(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Get(StatementParty.Customer, id, from, to);

    /// <summary>The same statement as an A4 PDF.</summary>
    [HttpGet("{id:int}/statement/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadCustomerStatementPdf")]
    public Task<IActionResult> StatementPdf(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Pdf(StatementParty.Customer, id, from, to);

    /// <summary>Sends the statement to the receipt printer. Answers 200 with <c>printed: false</c> when the printer is unavailable.</summary>
    [HttpPost("{id:int}/statement/print")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<StatementPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printCustomerStatement")]
    public Task<ActionResult<StatementPrintResultDto>> PrintStatement(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Print(StatementParty.Customer, id, from, to);
}

/// <summary>A supplier's statement of account (in the supplier's currency): what the shop owed at the start of the period, every purchase
/// and payment, what it owes at its end.</summary>
[Route("api/v1/suppliers")]
public sealed class SupplierStatementsController : StatementControllerBase
{
    public SupplierStatementsController(IStatementApiService statements, IStringLocalizer<SharedResource> text) : base(statements, text)
    {
    }

    /// <summary>A supplier's statement of account for the period.</summary>
    [HttpGet("{id:int}/statement")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<StatementDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getSupplierStatement")]
    public Task<ActionResult<StatementDto>> Statement(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Get(StatementParty.Supplier, id, from, to);

    /// <summary>The same statement as an A4 PDF.</summary>
    [HttpGet("{id:int}/statement/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "downloadSupplierStatementPdf")]
    public Task<IActionResult> StatementPdf(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Pdf(StatementParty.Supplier, id, from, to);

    /// <summary>Sends the statement to the receipt printer. Answers 200 with <c>printed: false</c> when the printer is unavailable.</summary>
    [HttpPost("{id:int}/statement/print")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<StatementPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printSupplierStatement")]
    public Task<ActionResult<StatementPrintResultDto>> PrintStatement(int id, [FromQuery] DateOnly? from, [FromQuery] DateOnly? to)
        => Print(StatementParty.Supplier, id, from, to);
}
