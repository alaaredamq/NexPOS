using System.Globalization;
using Application.IServices.Finance;
using Core.Auditing;
using Core.Entities.Finance;
using Core.Entities.Logging;
using Core.Time;
using Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace Application.Services.Finance;

public sealed record EmployeeInput(
    string FirstName, string LastName, string? Phone, string? Position, DateOnly? HireDate, decimal MonthlySalary, int CurrencyId, bool IsActive,
    string? Notes, int? UserId = null);

/// <summary>A user that can be linked to an employee, and the employee it is linked to now (if any).</summary>
public sealed record EmployeeUserOption(int Id, string Username, string Name, string Role, bool IsActive, int? EmployeeId, string? EmployeeName);

/// <param name="Month"><c>yyyy-MM</c>: the salary month it counts for.</param>
/// <param name="Day">The local day it was paid (not in the future).</param>
/// <param name="PaidFrom">Ignored for a deduction (no money moves).</param>
public sealed record EmployeePaymentInput(EmployeePaymentType Type, string Month, decimal Amount, DateOnly Day, ExpensePaidFrom PaidFrom, string? Notes);

/// <summary>One employee's month: what they earn (salary + bonuses - deductions), what they got (salary paid + advances), what is left.</summary>
public sealed record PayrollRow(
    int EmployeeId, string Name, string? Position, bool IsActive, int CurrencyId, string CurrencyNotation,
    decimal Salary, decimal Bonuses, decimal Deductions, decimal SalaryPaid, decimal Advances, int AbsentDays = 0)
{
    public decimal Due => Salary + Bonuses - Deductions;
    public decimal Paid => SalaryPaid + Advances;
    public decimal Left => Due - Paid;
}

/// <summary>Why something was refused (<see cref="Code"/> is the API's error code).</summary>
public sealed class EmployeeRuleException(string code, string message) : InvalidOperationException(message)
{
    public string Code { get; } = code;
}

public interface IEmployeeService
{
    Task<IReadOnlyList<Employee>> ListAsync(bool includeInactive);

    Task<Employee?> GetAsync(int id);

    Task<Employee> CreateAsync(EmployeeInput input, int userId);

    Task<Employee?> UpdateAsync(int id, EmployeeInput input, int userId);

    /// <summary>Every user (not deleted) with the employee each is linked to, for picking an employee's app login.</summary>
    Task<IReadOnlyList<EmployeeUserOption>> UserOptionsAsync();

    /// <summary>The employee's pay lines, newest first; <paramref name="month"/> (<c>yyyy-MM</c>) keeps one month.</summary>
    Task<IReadOnlyList<EmployeePayment>?> PaymentsAsync(int employeeId, string? month);

    /// <summary>Records a salary, advance, bonus (each paid as a "Salaries" expense from <see cref="EmployeePaymentInput.PaidFrom"/>) or a
    /// deduction. Throws <see cref="EmployeeRuleException"/>; null for an unknown employee.</summary>
    Task<EmployeePayment?> PayAsync(int employeeId, EmployeePaymentInput input, int userId);

    /// <summary>Takes a pay line back; its expense is cancelled too (the money movement stays, as for any cancelled expense).</summary>
    Task<EmployeePayment?> CancelPaymentAsync(int paymentId, int userId);

    /// <summary>Every active employee, and anyone with pay lines that month, for the month <c>yyyy-MM</c>.</summary>
    Task<IReadOnlyList<PayrollRow>> PayrollAsync(string month);
}

/// <summary>
/// Staff and their pay. Money paid to an employee is an expense in the "Salaries" category (paid from the drawer, Whish, the bank ...) so it
/// leaves the drawer or the wallet and counts in profit and loss exactly like rent; the pay line keeps which expense paid it.
/// </summary>
public sealed class EmployeeService(ErpDbContext db, IExpenseService expenses, IAuditTrail audit) : IEmployeeService
{
    public const string SalariesCategory = "Salaries";

    public async Task<IReadOnlyList<Employee>> ListAsync(bool includeInactive)
        => await db.Employees.AsNoTracking().Include(e => e.Currency).Include(e => e.User).ThenInclude(u => u!.Role)
            .Where(e => includeInactive || e.IsActive)
            .OrderByDescending(e => e.IsActive).ThenBy(e => e.FirstName).ThenBy(e => e.LastName)
            .ToListAsync();

    public Task<Employee?> GetAsync(int id)
        => db.Employees.AsNoTracking().Include(e => e.Currency).Include(e => e.User).ThenInclude(u => u!.Role).FirstOrDefaultAsync(e => e.Id == id);

    public async Task<IReadOnlyList<EmployeeUserOption>> UserOptionsAsync()
    {
        var users = await db.Users.AsNoTracking().Include(u => u.Role).Where(u => !u.IsDeleted)
            .OrderByDescending(u => u.IsActive).ThenBy(u => u.Username).ToListAsync();
        var linked = await db.Employees.AsNoTracking().Where(e => e.UserId != null)
            .Select(e => new { e.UserId, e.Id, e.FirstName, e.LastName }).ToListAsync();
        return users.Select(u =>
        {
            var e = linked.FirstOrDefault(l => l.UserId == u.Id);
            return new EmployeeUserOption(u.Id, u.Username, u.GetFullName(), u.Role?.Name ?? "", u.IsActive, e?.Id,
                e is null ? null : $"{e.FirstName} {e.LastName}".Trim());
        }).ToList();
    }

    public async Task<Employee> CreateAsync(EmployeeInput input, int userId)
    {
        var employee = new Employee { CreatedAt = DateTime.UtcNow };
        await ApplyAsync(employee, input);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Create, $"Employee '{employee.FullName}' added", "Employee", entityId: employee.Id, entityLabel: employee.FullName,
            details: new { employee.Position, employee.MonthlySalary, employee.CurrencyId });
        return (await GetAsync(employee.Id))!;
    }

    public async Task<Employee?> UpdateAsync(int id, EmployeeInput input, int userId)
    {
        var employee = await db.Employees.FirstOrDefaultAsync(e => e.Id == id);
        if (employee is null) return null;
        await ApplyAsync(employee, input);
        employee.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        return await GetAsync(id);
    }

    public async Task<IReadOnlyList<EmployeePayment>?> PaymentsAsync(int employeeId, string? month)
    {
        if (!await db.Employees.AnyAsync(e => e.Id == employeeId)) return null;
        var query = db.EmployeePayments.AsNoTracking().Where(p => p.EmployeeId == employeeId);
        if (!string.IsNullOrWhiteSpace(month)) query = query.Where(p => p.Month == month);
        return await query.OrderByDescending(p => p.PaidAt).ThenByDescending(p => p.Id).ToListAsync();
    }

    public async Task<EmployeePayment?> PayAsync(int employeeId, EmployeePaymentInput input, int userId)
    {
        var employee = await GetAsync(employeeId);
        if (employee is null) return null;
        var month = ParseMonth(input.Month);
        if (input.Amount <= 0) throw new EmployeeRuleException("bad_amount", "The amount must be above zero.");
        var amount = Math.Round(input.Amount, 2);

        // Salary, advance and bonus are money out of the shop: a "Salaries" expense, which takes it out of the drawer / Whish wallet and
        // counts in profit and loss. A deduction only lowers what the month owes.
        int? expenseId = null;
        if (input.Type != EmployeePaymentType.Deduction)
        {
            try
            {
                var expense = await expenses.CreateAsync(new NewExpense(
                    input.Day.ToDateTime(TimeOnly.MinValue),
                    SalariesCategory,
                    employee.FullName,
                    $"{input.Type} {month}",
                    string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim(),
                    amount,
                    employee.CurrencyId,
                    0m,
                    null,
                    input.PaidFrom), userId);
                expenseId = expense.Id;
            }
            catch (ExpenseRuleException ex)
            {
                throw new EmployeeRuleException(ex.Code, ex.Message);
            }
        }
        else if (input.Day.ToDateTime(TimeOnly.MinValue) > DateTime.Now.Date)
        {
            throw new EmployeeRuleException(ExpenseRuleException.FutureDate, "The date cannot be in the future.");
        }

        var payment = new EmployeePayment
        {
            EmployeeId = employeeId,
            Type = input.Type,
            Month = month,
            Amount = amount,
            CurrencyId = employee.CurrencyId,
            PaidAt = input.Day.ToDateTime(TimeOnly.MinValue) == DateTime.Now.Date ? DateTime.UtcNow : input.Day.ToDateTime(new TimeOnly(12, 0)).LocalToUtc(),
            ExpenseId = expenseId,
            Notes = string.IsNullOrWhiteSpace(input.Notes) ? null : input.Notes.Trim()[..Math.Min(input.Notes.Trim().Length, 500)],
            UserId = userId,
            CreatedAt = DateTime.UtcNow,
        };
        db.EmployeePayments.Add(payment);
        try
        {
            await db.SaveChangesAsync();
        }
        catch
        {
            // The expense was saved in its own transaction: take it back so no money is shown paid without its pay line.
            if (expenseId is { } id) await expenses.CancelAsync(id, userId, "Pay line could not be saved");
            throw;
        }

        audit.LogBusiness(AuditActions.Create, $"{input.Type} of {amount:0.##} for {employee.FullName} ({month})", "EmployeePayment",
            entityId: payment.Id, entityLabel: employee.FullName,
            details: new { employeeId, type = input.Type.ToString(), month, amount, paidFrom = input.PaidFrom.ToString(), expenseId });
        return payment;
    }

    public async Task<EmployeePayment?> CancelPaymentAsync(int paymentId, int userId)
    {
        var payment = await db.EmployeePayments.FirstOrDefaultAsync(p => p.Id == paymentId);
        if (payment is null) return null;
        if (payment.IsCancelled) throw new EmployeeRuleException(ExpenseRuleException.AlreadyCancelled, "This pay line is already cancelled.");

        if (payment.ExpenseId is { } expenseId)
        {
            try { await expenses.CancelAsync(expenseId, userId, $"{payment.Type} {payment.Month} cancelled"); }
            catch (ExpenseRuleException ex) when (ex.Code == ExpenseRuleException.AlreadyCancelled) { }
        }

        payment.IsCancelled = true;
        payment.CancelledAt = DateTime.UtcNow;
        payment.UpdatedAt = DateTime.UtcNow;
        await db.SaveChangesAsync();
        audit.LogBusiness(AuditActions.Update, $"{payment.Type} {payment.Month} of employee {payment.EmployeeId} cancelled", "EmployeePayment",
            entityId: payment.Id, details: new { payment.EmployeeId, type = payment.Type.ToString(), payment.Month, payment.Amount });
        return payment;
    }

    public async Task<IReadOnlyList<PayrollRow>> PayrollAsync(string month)
    {
        month = ParseMonth(month);
        var lines = await db.EmployeePayments.AsNoTracking().Where(p => p.Month == month && !p.IsCancelled).ToListAsync();
        var ids = lines.Select(l => l.EmployeeId).ToHashSet();
        var employees = await db.Employees.AsNoTracking().Include(e => e.Currency)
            .Where(e => e.IsActive || ids.Contains(e.Id))
            .OrderBy(e => e.FirstName).ThenBy(e => e.LastName).ToListAsync();

        // Days marked absent that month (attendance), shown so a deduction can be made for them.
        var (first, last) = AttendanceService.MonthRange(month);
        var (from, to) = (first.ToDateTime(TimeOnly.MinValue), last.ToDateTime(TimeOnly.MinValue));
        var absent = (await db.AttendanceRecords.AsNoTracking()
                .Where(r => r.Day >= from && r.Day <= to && r.Status == AttendanceStatus.Absent)
                .Select(r => r.EmployeeId).ToListAsync())
            .GroupBy(id => id).ToDictionary(g => g.Key, g => g.Count());

        decimal Sum(int id, EmployeePaymentType type) => lines.Where(l => l.EmployeeId == id && l.Type == type).Sum(l => l.Amount);
        return employees.Select(e => new PayrollRow(
            e.Id, e.FullName, e.Position, e.IsActive, e.CurrencyId, e.Currency?.Notation ?? "",
            e.IsActive ? e.MonthlySalary : 0m,
            Sum(e.Id, EmployeePaymentType.Bonus),
            Sum(e.Id, EmployeePaymentType.Deduction),
            Sum(e.Id, EmployeePaymentType.Salary),
            Sum(e.Id, EmployeePaymentType.Advance),
            absent.GetValueOrDefault(e.Id))).ToList();
    }

    private async Task ApplyAsync(Employee employee, EmployeeInput input)
    {
        var first = input.FirstName?.Trim() ?? "";
        var last = input.LastName?.Trim() ?? "";
        if (first.Length == 0) throw new EmployeeRuleException("first_name_required", "Enter the first name.");
        if (input.MonthlySalary < 0) throw new EmployeeRuleException("bad_salary", "The salary cannot be below zero.");
        if (!await db.Currencies.AnyAsync(c => c.Id == input.CurrencyId))
            throw new EmployeeRuleException(ExpenseRuleException.UnknownCurrency, "Pick the currency the salary is paid in.");

        employee.FirstName = first[..Math.Min(first.Length, 100)];
        employee.LastName = last[..Math.Min(last.Length, 100)];
        employee.Phone = Clean(input.Phone, 30);
        employee.Position = Clean(input.Position, 100);
        employee.HireDate = input.HireDate?.ToDateTime(TimeOnly.MinValue);
        employee.MonthlySalary = Math.Round(input.MonthlySalary, 2);
        employee.CurrencyId = input.CurrencyId;
        employee.IsActive = input.IsActive;
        employee.Notes = Clean(input.Notes, 500);

        if (input.UserId is { } linkUserId && linkUserId != employee.UserId)
        {
            if (!await db.Users.AnyAsync(u => u.Id == linkUserId && !u.IsDeleted))
                throw new EmployeeRuleException("unknown_user", "Pick one of the app's users.");
            var other = await db.Employees.AsNoTracking().Where(e => e.UserId == linkUserId && e.Id != employee.Id)
                .Select(e => new { e.FirstName, e.LastName }).FirstOrDefaultAsync();
            if (other is not null)
                throw new EmployeeRuleException("user_taken", $"This user is already linked to {$"{other.FirstName} {other.LastName}".Trim()}.");
        }
        employee.UserId = input.UserId;
    }

    /// <summary>A <c>yyyy-MM</c> month, or a refusal.</summary>
    private static string ParseMonth(string? month)
    {
        if (month is null || !DateTime.TryParseExact(month.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            throw new EmployeeRuleException("bad_month", "Pick the month it counts for.");
        return parsed.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    }

    private static string? Clean(string? text, int max)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var t = text.Trim();
        return t.Length > max ? t[..max] : t;
    }
}
