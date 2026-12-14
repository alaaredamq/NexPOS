using Common.Licensing;
using System.Globalization;
using Application.IServices.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Api.Suppliers.Contracts;
using Web.Api.Receipts.Contracts;
using Web.Api.Vouchers;
using Web.Api.Vouchers.Contracts;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Suppliers;

/// <summary>Suppliers: list, details, create, edit, delete, the debt ledger and CSV export. Mirrors the Razor <c>SuppliersController</c>.</summary>
[Route("api/v1/suppliers")]
[SwaggerTag("Suppliers")]
[RequirePlan(ProFeature.Suppliers)]
public sealed class SuppliersController : ApiControllerBase
{
    private readonly ISupplierApiService _suppliers;
    private readonly IExportService _export;
    private readonly IStringLocalizer<SharedResource> _text;
    private readonly IVoucherApiService _vouchers;

    public SuppliersController(ISupplierApiService suppliers, IExportService export, IStringLocalizer<SharedResource> text, IVoucherApiService vouchers)
    {
        _suppliers = suppliers;
        _export = export;
        _text = text;
        _vouchers = vouchers;
    }

    /// <summary>One page of suppliers. <c>sort</c>: <c>name</c> (default), <c>email</c>, <c>phone</c>, <c>balance</c>, <c>isActive</c>, <c>discount</c>, <c>products</c>; <c>q</c> matches name, email and phone.</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<PagedResult<SupplierDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listSuppliers")]
    public async Task<PagedResult<SupplierDto>> List([FromQuery] PagedQuery query) => await _suppliers.ListAsync(query);

    /// <summary>Totals for the tiles above the list (all suppliers, not just the current page).</summary>
    [HttpGet("summary")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<SupplierSummaryDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getSupplierSummary")]
    public async Task<SupplierSummaryDto> Summary() => await _suppliers.SummaryAsync();

    /// <summary>The currencies the supplier form offers, and the one a new supplier starts with.</summary>
    [HttpGet("options")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<SupplierOptionsDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getSupplierOptions")]
    public async Task<SupplierOptionsDto> Options() => await _suppliers.OptionsAsync();

    /// <summary>One supplier with its balance.</summary>
    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<SupplierDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getSupplier")]
    public async Task<ActionResult<SupplierDto>> Get(int id) => await _suppliers.GetAsync(id) is { } supplier ? supplier : NotFound();

    /// <summary>Creates a supplier with a zero balance.</summary>
    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_Create)]
    [ProducesResponseType<SupplierDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createSupplier")]
    public async Task<ActionResult<SupplierDto>> Create(SupplierRequest request)
    {
        try
        {
            var created = await _suppliers.CreateAsync(request);
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (SupplierCurrencyException)
        {
            return ValidationFailure(nameof(SupplierRequest.CurrencyId), _text["Sup_CurrencyInvalid"].Value);
        }
    }

    /// <summary>
    /// Edits a supplier. The balance is not editable here: use the debt ledger. 409 <c>supplier_currency_has_balance</c> when the currency
    /// changes while the supplier has a balance (it is a number in their currency).
    /// </summary>
    [HttpPut("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_Edit)]
    [ProducesResponseType<SupplierDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "updateSupplier")]
    public async Task<ActionResult<SupplierDto>> Update(int id, SupplierRequest request)
    {
        try
        {
            return await _suppliers.UpdateAsync(id, request) is { } updated ? updated : NotFound();
        }
        catch (SupplierCurrencyException)
        {
            return ValidationFailure(nameof(SupplierRequest.CurrencyId), _text["Sup_CurrencyInvalid"].Value);
        }
        catch (Application.Services.Products.SupplierCurrencyLockedException ex)
        {
            return ConflictFailure("supplier_currency_has_balance",
                _text["Supplier_currency_has_balance", ex.Balance.ToString("N2", CultureInfo.InvariantCulture)].Value);
        }
    }

    /// <summary>Deletes a supplier. 409 <c>supplier_has_balance</c> while money is owed either way; 409 <c>supplier_in_use</c> while products (even deleted ones) or ledger rows point at it.</summary>
    [HttpDelete("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_Delete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "deleteSupplier")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            return await _suppliers.DeleteAsync(id) ? NoContent() : NotFound();
        }
        catch (SupplierHasBalanceException ex)
        {
            var amount = $"{ex.Notation}{ex.Balance.ToString("N2", CultureInfo.InvariantCulture)}";
            return ConflictFailure("supplier_has_balance", _text["Sup_HasBalance", amount].Value);
        }
        catch (SupplierInUseException)
        {
            return ConflictFailure("supplier_in_use", _text["Sup_InUse"].Value);
        }
    }

    /// <summary>The supplier's debt ledger, newest first.</summary>
    [HttpGet("{id:int}/debt-transactions")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<PagedResult<SupplierDebtEntryDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listSupplierDebtTransactions")]
    public async Task<ActionResult<PagedResult<SupplierDebtEntryDto>>> Ledger(int id, [FromQuery] PagedQuery query)
        => await _suppliers.LedgerAsync(id, query) is { } page ? page : NotFound();

    /// <summary>
    /// Corrects the balance by hand (a mistake, an opening balance). Not for payments: those are payment vouchers (<c>POST {id}/payments</c>),
    /// which move the money and print a paper. A reason is required and the entry is audited.
    /// </summary>
    [HttpPost("{id:int}/debt-transactions")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_AdjustDebt)]
    [ProducesResponseType<SupplierDebtResultDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addSupplierDebtTransaction")]
    public async Task<ActionResult<SupplierDebtResultDto>> AddDebt(int id, SupplierDebtRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        try
        {
            if (await _suppliers.AddDebtAsync(id, CurrentUserId, request) is not { } result) return NotFound();
            return Created($"/api/v1/suppliers/{id}/debt-transactions", result);
        }
        catch (Web.Api.Customers.DebtReasonRequiredException)
        {
            return ValidationFailure("note", _text["Debt_reason_required"].Value);
        }
    }

    /// <summary>The supplier's payment vouchers, newest first, cancelled ones included.</summary>
    [HttpGet("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<PagedResult<VoucherDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listSupplierPayments")]
    public async Task<PagedResult<VoucherDto>> Payments(int id, [FromQuery] PagedQuery query) => await _vouchers.ListAsync(VoucherAccount.Supplier(id), query);

    /// <summary>
    /// The shop pays the supplier: a payment voucher (PV-000001). Cash comes out of the open drawer of whoever records it, Whish out of the
    /// shop's wallet; money in another currency is converted to the supplier's. 409 <c>drawer_not_open</c> / <c>no_whish_wallet</c>.
    /// </summary>
    [HttpPost("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_Pay)]
    [ProducesResponseType<VoucherSavedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "paySupplier")]
    public async Task<ActionResult<VoucherSavedDto>> Pay(int id, VoucherRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        if (!VoucherApiService.TryParseMethod(request.Method, out _))
            return ValidationFailure("method", _text["Voucher_bad_method"].Value);
        var saved = await _vouchers.SaveAsync(VoucherAccount.Supplier(id), request, CurrentUserId);
        return Created($"/api/v1/suppliers/{id}/payments/{saved.Voucher.Id}", saved);
    }

    /// <summary>One payment voucher of the supplier.</summary>
    [HttpGet("{id:int}/payments/{voucherId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<VoucherDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getSupplierPayment")]
    public async Task<ActionResult<VoucherDto>> Payment(int id, int voucherId)
        => await _vouchers.GetAsync(VoucherAccount.Supplier(id), voucherId) is { } voucher ? voucher : NotFound();

    /// <summary>Cancels a payment voucher: what the shop owes comes back and so does the money (into the drawer or wallet). The voucher and its number stay.</summary>
    [HttpPost("{id:int}/payments/{voucherId:int}/cancel")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_AdjustDebt)]
    [ProducesResponseType<VoucherSavedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "cancelSupplierPayment")]
    public async Task<ActionResult<VoucherSavedDto>> CancelPayment(int id, int voucherId, VoucherCancelRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        return await _vouchers.CancelAsync(VoucherAccount.Supplier(id), voucherId, request.Reason, CurrentUserId) is { } saved ? saved : NotFound();
    }

    /// <summary>Prints the payment voucher on the receipt printer. <c>printed: false</c> (with the PDF link) when the printer is unavailable.</summary>
    [HttpPost("{id:int}/payments/{voucherId:int}/print")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [ProducesResponseType<ReceiptPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printSupplierPayment")]
    public async Task<ActionResult<ReceiptPrintResultDto>> PrintPayment(int id, int voucherId)
        => await _vouchers.PrintAsync(VoucherAccount.Supplier(id), voucherId) is { } result ? result : NotFound();

    /// <summary>The payment voucher as an A4 PDF.</summary>
    [HttpGet("{id:int}/payments/{voucherId:int}/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getSupplierPaymentPdf")]
    public async Task<IActionResult> PaymentPdf(int id, int voucherId)
        => await _vouchers.GetPdfAsync(VoucherAccount.Supplier(id), voucherId) is { } file ? File(file.Pdf, "application/pdf", file.FileName) : NotFound();

    /// <summary>All suppliers as a CSV file (the same export the Razor page offers).</summary>
    [HttpGet("export")]
    [RequirePermission(PermissionHelper.Permissions.Suppliers_View)]
    [Produces("text/csv")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/csv")]
    [SwaggerOperation(OperationId = "exportSuppliers")]
    public async Task<IActionResult> Export()
    {
        var csv = await _export.ExportSuppliersToCsvAsync();
        return File(csv, "text/csv", $"suppliers_export_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
    }
}
