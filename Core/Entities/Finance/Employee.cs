using System.ComponentModel.DataAnnotations;
using Core.Entities.Base;
using Core.Entities.Sales;
using Core.Entities.Users;

namespace Core.Entities.Finance;

/// <summary>Someone who works in the shop and is paid a monthly salary.</summary>
public class Employee : BaseEntity, IEntityBase<int>
{
    [StringLength(100)]
    public string FirstName { get; set; } = null!;

    [StringLength(100)]
    public string LastName { get; set; } = null!;

    [StringLength(30)]
    public string? Phone { get; set; }

    /// <summary>What they do ("Cashier", "Delivery").</summary>
    [StringLength(100)]
    public string? Position { get; set; }

    public DateTime? HireDate { get; set; }

    /// <summary>The salary of a full month, in <see cref="CurrencyId"/>.</summary>
    public decimal MonthlySalary { get; set; }

    public int CurrencyId { get; set; }

    public Currency Currency { get; set; } = null!;

    /// <summary>Someone who left: kept with their history, out of the payroll.</summary>
    public bool IsActive { get; set; } = true;

    [StringLength(500)]
    public string? Notes { get; set; }

    /// <summary>The app login of this employee (a cashier who sells at the till), or null for staff who never sign in. One user belongs
    /// to at most one employee.</summary>
    public int? UserId { get; set; }

    public User? User { get; set; }

    public string FullName => $"{FirstName} {LastName}".Trim();
}

public enum EmployeePaymentType
{
    /// <summary>Salary paid for <see cref="EmployeePayment.Month"/>.</summary>
    Salary = 0,
    /// <summary>Money given ahead, counted against the salary of <see cref="EmployeePayment.Month"/>.</summary>
    Advance = 1,
    /// <summary>Paid on top of the salary of <see cref="EmployeePayment.Month"/>.</summary>
    Bonus = 2,
    /// <summary>Taken off the salary of <see cref="EmployeePayment.Month"/> (absence, damage ...). No money moves.</summary>
    Deduction = 3,
}

/// <summary>
/// One line of an employee's pay: a salary, an advance or a bonus paid (each also an expense in "Salaries", so it leaves the drawer or the
/// Whish wallet and counts in profit and loss), or a deduction (no money moves). Each counts for one month.
/// </summary>
public class EmployeePayment : BaseEntity, IEntityBase<int>
{
    public int EmployeeId { get; set; }

    public Employee Employee { get; set; } = null!;

    public EmployeePaymentType Type { get; set; }

    /// <summary>The month it counts for, <c>yyyy-MM</c>.</summary>
    [StringLength(7)]
    public string Month { get; set; } = null!;

    /// <summary>Always positive, in the employee's currency.</summary>
    public decimal Amount { get; set; }

    public int CurrencyId { get; set; }

    /// <summary>The day it was paid (UTC).</summary>
    public DateTime PaidAt { get; set; }

    /// <summary>The expense that paid it (null for a deduction).</summary>
    public int? ExpenseId { get; set; }

    [StringLength(500)]
    public string? Notes { get; set; }

    public int UserId { get; set; }

    public bool IsCancelled { get; set; }

    public DateTime? CancelledAt { get; set; }
}
