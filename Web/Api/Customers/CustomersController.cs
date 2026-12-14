using Application.IServices.Reports;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Web.Api.Receipts.Contracts;
using Web.Api.Vouchers;
using Web.Api.Vouchers.Contracts;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Customers.Contracts;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Customers;

/// <summary>Customers and their debt ledger: list, details, create, edit, delete, CSV export, manual debt entries. Mirrors the Razor <c>CustomersController</c>.</summary>
[Route("api/v1/customers")]
public sealed class CustomersController : ApiControllerBase
{
    private readonly ICustomerApiService _customers;
    private readonly IExportService _export;
    private readonly IVoucherApiService _vouchers;
    private readonly IStringLocalizer<SharedResource> _text;

    public CustomersController(ICustomerApiService customers, IExportService export, IVoucherApiService vouchers, IStringLocalizer<SharedResource> text)
    {
        _customers = customers;
        _export = export;
        _vouchers = vouchers;
        _text = text;
    }

    /// <summary>
    /// One page of customers. <c>sort</c>: <c>name</c> (default), <c>email</c>, <c>phoneNumber</c>, <c>address</c>, <c>ordersCount</c>,
    /// <c>totalSpent</c>, <c>balance</c>, <c>isActive</c>; <c>q</c> matches the name, email and phone number.
    /// </summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<PagedResult<CustomerDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listCustomers")]
    public async Task<PagedResult<CustomerDto>> List([FromQuery] PagedQuery query) => await _customers.ListAsync(query);

    /// <summary>Totals for the tiles above the list (all customers, not just the current page).</summary>
    [HttpGet("summary")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<CustomerSummaryDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getCustomerSummary")]
    public async Task<CustomerSummaryDto> Summary() => await _customers.SummaryAsync();

    /// <summary>The customer, the figures of the details page and the 10 latest orders.</summary>
    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<CustomerDetailsDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCustomer")]
    public async Task<ActionResult<CustomerDetailsDto>> Get(int id)
        => await _customers.GetDetailsAsync(id) is { } details ? details : NotFound();

    /// <summary>Creates a customer. Only the first and last name are required.</summary>
    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Customers_Create)]
    [ProducesResponseType<CustomerDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createCustomer")]
    public async Task<ActionResult<CustomerDto>> Create(CustomerRequest request)
    {
        try
        {
            var created = await _customers.CreateAsync(request);
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (CustomerRuleException ex)
        {
            return ValidationFailure(ex.Field, ex.Message);
        }
    }

    /// <summary>Changes the contact details and the active flag. The balance is not editable here: it only moves through the debt ledger.</summary>
    [HttpPut("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Customers_Edit)]
    [ProducesResponseType<CustomerDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "updateCustomer")]
    public async Task<ActionResult<CustomerDto>> Update(int id, CustomerRequest request)
    {
        try
        {
            return await _customers.UpdateAsync(id, request) is { } updated ? updated : NotFound();
        }
        catch (CustomerRuleException ex)
        {
            return ValidationFailure(ex.Field, ex.Message);
        }
    }

    /// <summary>Deletes (soft) a customer whose balance is zero. 409 <c>customer_has_balance</c> otherwise: settle the debt or deactivate the customer.</summary>
    [HttpDelete("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Customers_Delete)]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "deleteCustomer")]
    public async Task<IActionResult> Delete(int id)
    {
        try
        {
            return await _customers.DeleteAsync(id) ? NoContent() : NotFound();
        }
        catch (CustomerHasBalanceException ex)
        {
            return ConflictFailure("customer_has_balance", ex.Message);
        }
    }

    /// <summary>The customer's debt ledger, newest first. Same <c>page</c> / <c>pageSize</c> as the lists; <c>sort</c> and <c>q</c> are ignored.</summary>
    [HttpGet("{id:int}/debt-transactions")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<PagedResult<CustomerDebtTransactionDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listCustomerDebtTransactions")]
    public async Task<ActionResult<PagedResult<CustomerDebtTransactionDto>>> DebtTransactions(int id, [FromQuery] PagedQuery query)
        => await _customers.ListDebtTransactionsAsync(id, query) is { } page ? page : NotFound();

    /// <summary>
    /// Corrects the balance by hand (a mistake, an old debt brought in). Not for payments: those are receipt vouchers
    /// (<c>POST {id}/payments</c>), which move the money and print a paper. A reason is required and the entry is audited.
    /// There is no cap: going below zero leaves the business owing the customer.
    /// </summary>
    [HttpPost("{id:int}/debt-transactions")]
    [RequirePermission(PermissionHelper.Permissions.Customers_AdjustDebt)]
    [ProducesResponseType<CustomerDebtResultDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addCustomerDebtTransaction")]
    public async Task<ActionResult<CustomerDebtResultDto>> AddDebtTransaction(int id, CustomerDebtRequest request)
    {
        try
        {
            var result = await _customers.AddDebtTransactionAsync(id, CurrentUserId, request);
            return result is null ? NotFound() : StatusCode(StatusCodes.Status201Created, result);
        }
        catch (DebtReasonRequiredException)
        {
            return ValidationFailure("note", _text["Debt_reason_required"].Value);
        }
    }

    /// <summary>The customer's receipt vouchers (payments), newest first, cancelled ones included.</summary>
    [HttpGet("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<PagedResult<VoucherDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listCustomerPayments")]
    public async Task<PagedResult<VoucherDto>> Payments(int id, [FromQuery] PagedQuery query) => await _vouchers.ListAsync(VoucherAccount.Customer(id), query);

    /// <summary>
    /// The customer pays towards what they owe: a receipt voucher (RV-000001). Cash goes into the open drawer of whoever records it,
    /// Whish into the shop's wallet; money in another currency counts at today's rate. 409 <c>drawer_not_open</c> / <c>no_whish_wallet</c>.
    /// </summary>
    [HttpPost("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Customers_CollectPayment)]
    [ProducesResponseType<VoucherSavedDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "collectCustomerPayment")]
    public async Task<ActionResult<VoucherSavedDto>> CollectPayment(int id, VoucherRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        if (!VoucherApiService.TryParseMethod(request.Method, out _))
            return ValidationFailure("method", _text["Voucher_bad_method"].Value);
        var saved = await _vouchers.SaveAsync(VoucherAccount.Customer(id), request, CurrentUserId);
        return Created($"/api/v1/customers/{id}/payments/{saved.Voucher.Id}", saved);
    }

    /// <summary>One receipt voucher of the customer.</summary>
    [HttpGet("{id:int}/payments/{voucherId:int}")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<VoucherDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCustomerPayment")]
    public async Task<ActionResult<VoucherDto>> Payment(int id, int voucherId)
        => await _vouchers.GetAsync(VoucherAccount.Customer(id), voucherId) is { } voucher ? voucher : NotFound();

    /// <summary>Cancels a receipt voucher: the debt comes back and so does the money (off the drawer or wallet). The voucher and its number stay.</summary>
    [HttpPost("{id:int}/payments/{voucherId:int}/cancel")]
    [RequirePermission(PermissionHelper.Permissions.Customers_AdjustDebt)]
    [ProducesResponseType<VoucherSavedDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "cancelCustomerPayment")]
    public async Task<ActionResult<VoucherSavedDto>> CancelPayment(int id, int voucherId, VoucherCancelRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        return await _vouchers.CancelAsync(VoucherAccount.Customer(id), voucherId, request.Reason, CurrentUserId) is { } saved ? saved : NotFound();
    }

    /// <summary>Prints the receipt voucher on the receipt printer. <c>printed: false</c> (with the PDF link) when the printer is unavailable.</summary>
    [HttpPost("{id:int}/payments/{voucherId:int}/print")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [ProducesResponseType<ReceiptPrintResultDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "printCustomerPayment")]
    public async Task<ActionResult<ReceiptPrintResultDto>> PrintPayment(int id, int voucherId)
        => await _vouchers.PrintAsync(VoucherAccount.Customer(id), voucherId) is { } result ? result : NotFound();

    /// <summary>The receipt voucher as an A4 PDF.</summary>
    [HttpGet("{id:int}/payments/{voucherId:int}/pdf")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [Produces("application/pdf", "application/json")]
    [ProducesResponseType(typeof(FileContentResult), StatusCodes.Status200OK, "application/pdf")]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getCustomerPaymentPdf")]
    public async Task<IActionResult> PaymentPdf(int id, int voucherId)
        => await _vouchers.GetPdfAsync(VoucherAccount.Customer(id), voucherId) is { } file ? File(file.Pdf, "application/pdf", file.FileName) : NotFound();

    /// <summary>All customers as a CSV file (the same export the Razor page offers).</summary>
    [HttpGet("export")]
    [RequirePermission(PermissionHelper.Permissions.Customers_View)]
    [Produces("text/csv")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/csv")]
    [SwaggerOperation(OperationId = "exportCustomers")]
    public async Task<IActionResult> Export()
    {
        var csv = await _export.ExportCustomersToCsvAsync();
        return File(csv, "text/csv", $"customers_export_{DateTime.Now:yyyyMMdd_HHmmss}.csv");
    }
}
