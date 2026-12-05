using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.CreditNotes.Contracts;
using Web.Api.Infrastructure;
using Web.Api.Receipts.Contracts;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.CreditNotes;

/// <summary>
/// Returns against sales (credit notes). A return is dated the day it is made, so it lowers that day's sales and VAT and never changes a
/// VAT period that was already filed; it puts the units back on the shelf (unless they were thrown away) and gives the money back by cash
/// from the drawer, credit on the customer's account, Whish, or another way (recorded only). A credit note is final.
/// Broken rules come back as problem JSON with a <c>code</c> (see <c>BooksRuleExceptionFilter</c>).
/// </summary>
[Route("api/v1/credit-notes")]
[SwaggerTag("Credit notes")]
public sealed class CreditNotesController(ICreditNoteApiService notes) : ApiControllerBase
{
    /// <summary>One page of returns, newest first, filtered by local days and a search (number, receipt, customer, reason).</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [ProducesResponseType<PagedResult<CreditNoteDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listCreditNotes")]
    public async Task<PagedResult<CreditNoteDto>> List([FromQuery] PagedQuery query, [FromQuery] CreditNoteListQuery filter)
        => await notes.ListAsync(query, filter);

    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [ProducesResponseType<CreditNoteDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCreditNote")]
    public async Task<ActionResult<CreditNoteDto>> Get(int id) => await notes.GetAsync(id) is { } note ? note : NotFound();

    /// <summary>Prints the credit note on the receipt printer. <c>printed: false</c> (with the PDF link) when the printer is unavailable.</summary>
    [HttpPost("{id:int}/print")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [ProducesResponseType<ReceiptPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printCreditNote")]
    public async Task<ActionResult<ReceiptPrintResultDto>> Print(int id) => await notes.PrintAsync(id) is { } result ? result : NotFound();

    /// <summary>The credit note as an A4 PDF, to hand or send to the customer or the accountant.</summary>
    [HttpGet("{id:int}/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCreditNotePdf")]
    public async Task<IActionResult> Pdf(int id)
        => await notes.GetPdfAsync(id) is { } file ? File(file.Pdf, "application/pdf", file.FileName) : NotFound();

    /// <summary>A receipt seen for a return: what is left on each line, its returns, whether it can still be voided, and how the money can go back.</summary>
    [HttpGet("receipt/{receiptId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Sales_View)]
    [ProducesResponseType<ReceiptReturnsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getReceiptReturns")]
    public async Task<ActionResult<ReceiptReturnsDto>> ForReceipt(int receiptId)
        => await notes.ForReceiptAsync(receiptId, CurrentUserId) is { } returns ? returns : NotFound();

    /// <summary>Makes a return dated now, all in one transaction. 400 <c>no_lines</c> / <c>bad_quantity</c> / <c>unknown_line</c> /
    /// <c>reason_required</c> / <c>account_needs_customer</c>; 404 <c>receipt_not_found</c>; 409 <c>receipt_void</c> / <c>quantity_exceeds_left</c> /
    /// <c>drawer_not_open</c> / <c>no_whish_wallet</c> / <c>period_filed</c>.</summary>
    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Sales_Edit)]
    [ProducesResponseType<CreditNoteDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createCreditNote")]
    public async Task<ActionResult<CreditNoteDto>> Create(CreditNoteRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        var created = await notes.CreateAsync(request, CurrentUserId);
        return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
    }
}
