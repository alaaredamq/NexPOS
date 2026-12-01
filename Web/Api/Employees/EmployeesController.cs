using System.ComponentModel.DataAnnotations;
using System.Globalization;
using Application.Services.Finance;
using Core.Entities.Finance;
using Microsoft.AspNetCore.Mvc;
using Swashbuckle.AspNetCore.Annotations;
using Web.Api.Infrastructure;
using Web.Attributes;
using Web.Helpers;

namespace Web.Api.Employees;

public sealed record EmployeeDto
{
    public required int Id { get; init; }

    public required string FirstName { get; init; }

    public required string LastName { get; init; }

    public required string Name { get; init; }

    public string? Phone { get; init; }

    public string? Position { get; init; }

    /// <summary><c>yyyy-MM-dd</c>.</summary>
    public string? HireDate { get; init; }

    public required decimal MonthlySalary { get; init; }

    public required int CurrencyId { get; init; }

    public required string CurrencyNotation { get; init; }

    public required bool IsActive { get; init; }

    public string? Notes { get; init; }

    /// <summary>The linked app login (null: this employee does not sign in).</summary>
    public int? UserId { get; init; }

    public string? Username { get; init; }

    /// <summary>The role of the linked login (Cashier, Manager ...).</summary>
    public string? UserRole { get; init; }
}

public sealed record EmployeeUserOptionDto
{
    public required int Id { get; init; }

    public required string Username { get; init; }

    public required string Name { get; init; }

    public required string Role { get; init; }

    public required bool IsActive { get; init; }

    /// <summary>The employee this user is linked to now, if any.</summary>
    public int? EmployeeId { get; init; }

    public string? EmployeeName { get; init; }
}

public sealed record EmployeeRequest
{
    [Required, StringLength(100)]
    public required string FirstName { get; init; }

    [StringLength(100)]
    public string LastName { get; init; } = "";

    [StringLength(30)]
    public string? Phone { get; init; }

    [StringLength(100)]
    public string? Position { get; init; }

    public DateOnly? HireDate { get; init; }

    [Range(0, 1_000_000_000_000)]
    public required decimal MonthlySalary { get; init; }

    public required int CurrencyId { get; init; }

    public bool IsActive { get; init; } = true;

    [StringLength(500)]
    public string? Notes { get; init; }

    /// <summary>The app login to link (a user not linked to another employee); null for none.</summary>
    public int? UserId { get; init; }
}

public sealed record EmployeePaymentDto
{
    public required int Id { get; init; }

    public required int EmployeeId { get; init; }

    /// <summary><c>salary</c>, <c>advance</c>, <c>bonus</c> or <c>deduction</c>.</summary>
    public required string Type { get; init; }

    /// <summary><c>yyyy-MM</c>.</summary>
    public required string Month { get; init; }

    public required decimal Amount { get; init; }

    public required DateTime PaidAt { get; init; }

    public int? ExpenseId { get; init; }

    public string? Notes { get; init; }

    public required bool IsCancelled { get; init; }
}

public sealed record EmployeePaymentRequest
{
    /// <summary><c>salary</c>, <c>advance</c>, <c>bonus</c> or <c>deduction</c>.</summary>
    [Required, RegularExpression("(?i)^(salary|advance|bonus|deduction)$")]
    public required string Type { get; init; }

    /// <summary>The month it counts for, <c>yyyy-MM</c>.</summary>
    [Required, RegularExpression(@"^\d{4}-\d{2}$")]
    public required string Month { get; init; }

    [Range(0.01, 1_000_000_000_000)]
    public required decimal Amount { get; init; }

    /// <summary>The day it was paid (default today).</summary>
    public DateOnly? Day { get; init; }

    /// <summary><c>drawer</c>, <c>whish</c>, <c>bank</c> or <c>other</c> (ignored for a deduction).</summary>
    [RegularExpression("(?i)^(drawer|whish|bank|other)$")]
    public string PaidFrom { get; init; } = "drawer";

    [StringLength(500)]
    public string? Notes { get; init; }
}

public sealed record PayrollRowDto
{
    public required int EmployeeId { get; init; }

    public required string Name { get; init; }

    public string? Position { get; init; }

    public required bool IsActive { get; init; }

    public required string CurrencyNotation { get; init; }

    public required decimal Salary { get; init; }

    public required decimal Bonuses { get; init; }

    public required decimal Deductions { get; init; }

    /// <summary>Salary + bonuses - deductions.</summary>
    public required decimal Due { get; init; }

    public required decimal SalaryPaid { get; init; }

    public required decimal Advances { get; init; }

    /// <summary>Salary paid + advances.</summary>
    public required decimal Paid { get; init; }

    /// <summary>Due - paid: still to pay (negative: paid ahead).</summary>
    public required decimal Left { get; init; }

    /// <summary>Days marked absent in the month (attendance); no money is taken off by itself.</summary>
    public required int AbsentDays { get; init; }
}

public sealed record PayrollDto
{
    public required string Month { get; init; }

    public required IReadOnlyList<PayrollRowDto> Rows { get; init; }
}

/// <summary>
/// Employees and their pay: salary, advance and bonus are paid as "Salaries" expenses (from the drawer, Whish, the bank ...), so they leave
/// the drawer / wallet and count in profit and loss; a deduction moves no money. The payroll of a month shows each employee's due, paid and
/// what is left. Refusals: 400 with a code (<c>bad_month</c>, <c>bad_amount</c>, <c>future_date</c>, <c>drawer_not_open</c>,
/// <c>no_whish_wallet</c>, <c>already_cancelled</c> ...).
/// </summary>
[Route("api/v1/employees")]
public sealed class EmployeesController : ApiControllerBase
{
    private readonly IEmployeeService _employees;

    public EmployeesController(IEmployeeService employees) => _employees = employees;

    [HttpGet]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<EmployeeDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listEmployees")]
    public async Task<IReadOnlyList<EmployeeDto>> List([FromQuery] bool includeInactive = false)
        => (await _employees.ListAsync(includeInactive)).Select(ToDto).ToList();

    [HttpGet("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getEmployee")]
    public async Task<ActionResult<EmployeeDto>> Get(int id)
        => await _employees.GetAsync(id) is { } e ? ToDto(e) : NotFound();

    [HttpPost]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "createEmployee")]
    public async Task<ActionResult<EmployeeDto>> Create(EmployeeRequest request)
    {
        try
        {
            return StatusCode(StatusCodes.Status201Created, ToDto(await _employees.CreateAsync(Input(request), CurrentUserId)));
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    [HttpPut("{id:int}")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<EmployeeDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "updateEmployee")]
    public async Task<ActionResult<EmployeeDto>> Update(int id, EmployeeRequest request)
    {
        try
        {
            return await _employees.UpdateAsync(id, Input(request), CurrentUserId) is { } e ? ToDto(e) : NotFound();
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>The app's users and the employee each is linked to, to pick an employee's login.</summary>
    [HttpGet("user-options")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<IReadOnlyList<EmployeeUserOptionDto>>(StatusCodes.Status200OK)]
    [SwaggerOperation(OperationId = "listEmployeeUserOptions")]
    public async Task<IReadOnlyList<EmployeeUserOptionDto>> UserOptions()
        => (await _employees.UserOptionsAsync()).Select(u => new EmployeeUserOptionDto
        {
            Id = u.Id, Username = u.Username, Name = u.Name, Role = u.Role, IsActive = u.IsActive, EmployeeId = u.EmployeeId, EmployeeName = u.EmployeeName,
        }).ToList();

    /// <summary>The employee's pay lines, newest first (<c>month</c>: one month only).</summary>
    [HttpGet("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<IReadOnlyList<EmployeePaymentDto>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "listEmployeePayments")]
    public async Task<ActionResult<IReadOnlyList<EmployeePaymentDto>>> Payments(int id, [FromQuery] string? month)
        => await _employees.PaymentsAsync(id, month) is { } rows ? rows.Select(ToDto).ToList() : NotFound();

    /// <summary>Pays a salary, an advance or a bonus (as a "Salaries" expense), or records a deduction.</summary>
    [HttpPost("{id:int}/payments")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<EmployeePaymentDto>(StatusCodes.Status201Created)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "addEmployeePayment")]
    public async Task<ActionResult<EmployeePaymentDto>> Pay(int id, EmployeePaymentRequest request)
    {
        try
        {
            var input = new EmployeePaymentInput(
                Enum.Parse<EmployeePaymentType>(request.Type, ignoreCase: true),
                request.Month,
                request.Amount,
                request.Day ?? DateOnly.FromDateTime(DateTime.Now),
                Enum.Parse<ExpensePaidFrom>(request.PaidFrom, ignoreCase: true),
                request.Notes);
            return await _employees.PayAsync(id, input, CurrentUserId) is { } p ? StatusCode(StatusCodes.Status201Created, ToDto(p)) : NotFound();
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>Takes a pay line back (its expense is cancelled too).</summary>
    [HttpPost("payments/{paymentId:int}/cancel")]
    [RequirePermission(PermissionHelper.Permissions.Employees_Manage)]
    [ProducesResponseType<EmployeePaymentDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status404NotFound, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "cancelEmployeePayment")]
    public async Task<ActionResult<EmployeePaymentDto>> Cancel(int paymentId)
    {
        try
        {
            return await _employees.CancelPaymentAsync(paymentId, CurrentUserId) is { } p ? ToDto(p) : NotFound();
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    /// <summary>Every employee's month (<c>month</c> = <c>yyyy-MM</c>, default this month): due, paid, left.</summary>
    [HttpGet("payroll")]
    [RequirePermission(PermissionHelper.Permissions.Employees_View)]
    [ProducesResponseType<PayrollDto>(StatusCodes.Status200OK)]
    [ProducesResponseType<ApiProblemDetails>(StatusCodes.Status400BadRequest, ApiProblem.ContentType)]
    [SwaggerOperation(OperationId = "getPayroll")]
    public async Task<ActionResult<PayrollDto>> Payroll([FromQuery] string? month)
    {
        var m = string.IsNullOrWhiteSpace(month) ? DateTime.Now.ToString("yyyy-MM", CultureInfo.InvariantCulture) : month;
        try
        {
            var rows = await _employees.PayrollAsync(m);
            return new PayrollDto
            {
                Month = m,
                Rows = rows.Select(r => new PayrollRowDto
                {
                    EmployeeId = r.EmployeeId, Name = r.Name, Position = r.Position, IsActive = r.IsActive, CurrencyNotation = r.CurrencyNotation,
                    Salary = r.Salary, Bonuses = r.Bonuses, Deductions = r.Deductions, Due = r.Due, SalaryPaid = r.SalaryPaid, Advances = r.Advances,
                    Paid = r.Paid, Left = r.Left, AbsentDays = r.AbsentDays,
                }).ToList(),
            };
        }
        catch (EmployeeRuleException ex)
        {
            return Failure(StatusCodes.Status400BadRequest, ex.Code, ex.Message);
        }
    }

    private static EmployeeInput Input(EmployeeRequest r)
        => new(r.FirstName, r.LastName, r.Phone, r.Position, r.HireDate, r.MonthlySalary, r.CurrencyId, r.IsActive, r.Notes, r.UserId);

    private static EmployeeDto ToDto(Employee e) => new()
    {
        Id = e.Id,
        FirstName = e.FirstName,
        LastName = e.LastName,
        Name = e.FullName,
        Phone = e.Phone,
        Position = e.Position,
        HireDate = e.HireDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        MonthlySalary = e.MonthlySalary,
        CurrencyId = e.CurrencyId,
        CurrencyNotation = e.Currency?.Notation ?? "",
        IsActive = e.IsActive,
        Notes = e.Notes,
        UserId = e.UserId,
        Username = e.User?.Username,
        UserRole = e.User?.Role?.Name,
    };

    private static EmployeePaymentDto ToDto(EmployeePayment p) => new()
    {
        Id = p.Id,
        EmployeeId = p.EmployeeId,
        Type = p.Type.ToString().ToLowerInvariant(),
        Month = p.Month,
        Amount = p.Amount,
        PaidAt = DateTime.SpecifyKind(p.PaidAt, DateTimeKind.Utc),
        ExpenseId = p.ExpenseId,
        Notes = p.Notes,
        IsCancelled = p.IsCancelled,
    };
}
