using Application.IServices.Finance;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Expenses.Contracts;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Expenses;

/// <summary>
/// The shop's running costs: rent, salaries, the generator, internet. Every plan. Paid from the drawer, an expense takes the cash out
/// of the user's open drawer; paid by Whish it is a withdrawal in the Whish wallet. A cancelled expense keeps that money movement.
/// </summary>
[Route("api/v1/expenses")]
[SwaggerTag("Expenses")]
public sealed class ExpensesController(IExpenseApiService expenses, IStringLocalizer<SharedResource> text) : ApiControllerBase
{
    /// <summary>One page of expenses, newest first. <c>sort</c>: <c>date</c> (default), <c>amount</c>, <c>category</c>, <c>payee</c>.</summary>
    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Expenses_View)]
    [ProducesResponseType<PagedResult<ExpenseDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listExpenses")]
    public async Task<PagedResult<ExpenseDto>> List([FromQuery] PagedQuery query, [FromQuery] ExpenseListQuery filter)
        => await expenses.ListAsync(query, filter);

    /// <summary>The tiles: recorded expenses per currency and per category for the same filters.</summary>
    [HttpGet("summary")]
    [RequirePermission(PermissionHelper.Permissions.Expenses_View)]
    [ProducesResponseType<ExpenseSummaryDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getExpensesSummary")]
    public async Task<ExpenseSummaryDto> Summary([FromQuery] PagedQuery query, [FromQuery] ExpenseListQuery filter)
        => await expenses.SummaryAsync(query, filter);

    /// <summary>What the form offers: categories (the usual ones, then the shop's own), currencies, and whether a Whish wallet is set up.</summary>
    [HttpGet("options")]
    [RequirePermission(PermissionHelper.Permissions.Expenses_View)]
    [ProducesResponseType<ExpenseOptionsDto>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "getExpenseOptions")]
    public async Task<ExpenseOptionsDto> Options() => await expenses.OptionsAsync();

    /// <summary>The filtered expenses as a CSV.</summary>
    [HttpGet("export")]
    [RequirePermission(PermissionHelper.Permissions.Expenses_View)]
    [Produces("text/csv")]
    [ProducesResponseType<FileContentResult>(StatusCodes.Status200OK, "text/csv")]
    [SwaggerOperation(OperationId = "exportExpenses")]
    public async Task<IActionResult> Export([FromQuery] PagedQuery query, [FromQuery] ExpenseListQuery filter)
        => File(await expenses.ExportAsync(query, filter), "text/csv", $"expenses_{DateTime.Now:yyyyMMdd_HHmmss}.csv");

    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Expenses_View)]
    [ProducesResponseType<ExpenseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getExpense")]
    public async Task<ActionResult<ExpenseDto>> Get(int id) => await expenses.GetAsync(id) is { } expense ? expense : NotFound();

    /// <summary>Records an expense and moves the money (drawer or Whish wallet) in one transaction. 400 with a <c>code</c> when a rule is broken;
    /// 409 <c>drawer_not_open</c> / <c>no_whish_wallet</c> when the money cannot come from where it was said to.</summary>
    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Expenses_Manage)]
    [ProducesResponseType<ExpenseDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createExpense")]
    public async Task<ActionResult<ExpenseDto>> Create(ExpenseRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        try
        {
            var created = await expenses.CreateAsync(request, CurrentUserId);
            return CreatedAtAction(nameof(Get), new { id = created.Id }, created);
        }
        catch (ExpenseRuleException ex)
        {
            return Rule(ex);
        }
    }

    /// <summary>Cancels an expense entered by mistake. The cash drop or wallet row stays: correct the drawer or the wallet by hand if the money did not leave.</summary>
    [HttpPost("{id:int}/cancel")]
    [RequirePermission(PermissionHelper.Permissions.Expenses_Manage)]
    [ProducesResponseType<ExpenseDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status409Conflict, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "cancelExpense")]
    public async Task<ActionResult<ExpenseDto>> Cancel(int id, ExpenseCancelRequest request)
    {
        if (CurrentUserId == 0) return Unauthorized();
        try
        {
            return await expenses.CancelAsync(id, CurrentUserId, request.Reason) is { } cancelled ? cancelled : NotFound();
        }
        catch (ExpenseRuleException ex)
        {
            return Rule(ex);
        }
    }

    private ObjectResult Rule(ExpenseRuleException ex)
    {
        var message = text["Exp_" + ex.Code].Value;
        return ex.Code is ExpenseRuleException.AlreadyCancelled or ExpenseRuleException.DrawerNotOpen or ExpenseRuleException.NoWhishWallet
            ? ConflictFailure(ex.Code, message)
            : Failure(StatusCodes.Status400BadRequest, ex.Code, message);
    }
}
