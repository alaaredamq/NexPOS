namespace Core.Enum;

public enum OrderStatus
{
    Pending = 0,
    Processing = 1,
    Shipped = 2,
    Delivered = 3,
    Cancelled = 4,
    Returned = 5
}

public enum PaymentStatus
{
    Pending = 0,
    Completed = 1,
    Failed = 2,
    Refunded = 3
}

/// <summary>
/// How VAT applies to what a product sells for. Zero-rated and exempt both charge no VAT, but a zero-rated sale is
/// still a taxable sale (it appears in the VAT return at 0%) while an exempt one stays out of it.
/// </summary>
public enum VatTreatment
{
    /// <summary>The shop's VAT rate (11% in Lebanon).</summary>
    Standard = 0,
    ZeroRated = 1,
    Exempt = 2,
}

public enum TaxType
{
    VAT = 0,
    SalesTax = 1,
    ServiceTax = 2,
    ExciseTax = 3,
    CustomTax = 4
}

/// <summary>
/// Labels a <c>CustomerDebtTransaction</c> entry for display/reporting. The transaction's
/// signed Amount (not this Type) is what actually drives the customer's balance.
/// </summary>
public enum CustomerDebtTransactionType
{
    /// <summary>A POS sale completed on the customer's account (positive amount).</summary>
    Sale = 0,
    /// <summary>A payment settling part of the balance (negative amount).</summary>
    Payment = 1,
    /// <summary>A manual correction entered by staff (either sign).</summary>
    ManualAdjustment = 2,
    /// <summary>A sale that was voided/cancelled: cancels out its Sale entry (negative amount).</summary>
    SaleReversal = 3,
    /// <summary>A debt sale moved to another customer: negative on the old customer, positive on the new one.</summary>
    SaleTransfer = 4,
    /// <summary>Items returned (a credit note) and their money given back as credit on the account (negative amount).</summary>
    SaleReturn = 5,
    /// <summary>A receipt voucher cancelled: puts back what its payment took off (positive amount).</summary>
    PaymentCancelled = 6
}

/// <summary>
/// Labels a <c>SupplierDebtTransaction</c> entry for display/reporting. The transaction's
/// signed Amount (not this Type) is what actually drives the supplier's balance.
/// </summary>
public enum SupplierDebtTransactionType
{
    /// <summary>Goods or services taken from the supplier on credit (positive amount).</summary>
    Purchase = 0,
    /// <summary>A payment made to the supplier settling part of the balance (negative amount).</summary>
    Payment = 1,
    /// <summary>A manual correction entered by staff (either sign).</summary>
    ManualAdjustment = 2,
    /// <summary>A payment voucher cancelled: puts back what its payment took off (positive amount).</summary>
    PaymentCancelled = 3
}