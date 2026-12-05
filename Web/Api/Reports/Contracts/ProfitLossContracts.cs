namespace Web.Api.Reports.Contracts;

/// <summary>Profit and loss of a period, in the shop's main currency (other currencies converted at today's rates).</summary>
public sealed record ProfitLossDto
{
    /// <summary><c>yyyy-MM-dd</c>, local days, both inclusive.</summary>
    public required string From { get; init; }

    public required string To { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>Receipts counted (void ones are left out).</summary>
    public required int SalesCount { get; init; }

    /// <summary>What customers paid, after discounts, VAT included.</summary>
    public required decimal SalesInclVat { get; init; }

    /// <summary>Given back on returns made in the period (credit notes), VAT included.</summary>
    public required decimal Returns { get; init; }

    /// <summary>The VAT inside the sales less the VAT given back on returns (owed to the state).</summary>
    public required decimal Vat { get; init; }

    /// <summary>Sales less returns and VAT.</summary>
    public required decimal NetSales { get; init; }

    /// <summary>Discounts given (already taken off the sales).</summary>
    public required decimal Discounts { get; init; }

    public required decimal CostOfGoods { get; init; }

    public required decimal GrossProfit { get; init; }

    /// <summary>Gross profit as a percentage of net sales; 0 without sales.</summary>
    public required decimal GrossMarginPercent { get; init; }

    /// <summary>Recorded expenses, before their VAT when the shop could claim it back.</summary>
    public required decimal Expenses { get; init; }

    public required decimal NetProfit { get; init; }

    /// <summary>Largest first.</summary>
    public required IReadOnlyList<ProfitLossCategoryDto> ExpensesByCategory { get; init; }

    /// <summary>One row per calendar month the period touches, oldest first.</summary>
    public required IReadOnlyList<ProfitLossMonthDto> Months { get; init; }

    /// <summary>Sale lines from before costs were saved with the sale: their cost is the product's cost price today.</summary>
    public required int EstimatedCostLines { get; init; }

    /// <summary>Sale lines whose product has no cost price: counted at no cost.</summary>
    public required int MissingCostLines { get; init; }
}

public sealed record ProfitLossCategoryDto
{
    public required string Category { get; init; }

    public required decimal Amount { get; init; }
}

public sealed record ProfitLossMonthDto
{
    /// <summary><c>yyyy-MM</c>.</summary>
    public required string Month { get; init; }

    public required decimal NetSales { get; init; }

    public required decimal CostOfGoods { get; init; }

    public required decimal Expenses { get; init; }

    public required decimal NetProfit { get; init; }
}
