namespace Web.Api.Reports.Contracts;

/// <summary>
/// One product over a period: quantity sold, sales and profit (net of VAT, in the shop's main currency at today's rates), the stock
/// movement, sales day by day, and the sale and purchase lines behind the figures. Sale and purchase lines keep their own currency.
/// </summary>
public sealed record ProductReportDto
{
    public required string From { get; init; }

    public required string To { get; init; }

    public required int ProductId { get; init; }

    public required string Name { get; init; }

    public string? Barcode { get; init; }

    public string? Unit { get; init; }

    public string? Category { get; init; }

    public required decimal StockNow { get; init; }

    public required string CurrencyCode { get; init; }

    public required string CurrencyNotation { get; init; }

    /// <summary>Receipts (not voided) with the product on them.</summary>
    public required int Receipts { get; init; }

    public required decimal QuantitySold { get; init; }

    /// <summary>What customers paid for it, VAT included, after discounts (a receipt discount is spread over its lines).</summary>
    public required decimal SalesInclVat { get; init; }

    public required decimal Vat { get; init; }

    public required decimal NetSales { get; init; }

    public required decimal CostOfGoods { get; init; }

    public required decimal Profit { get; init; }

    /// <summary>Profit as a percentage of net sales; null with no sales.</summary>
    public decimal? MarginPercent { get; init; }

    /// <summary>Average price paid per unit, VAT included; null with nothing sold.</summary>
    public decimal? AveragePrice { get; init; }

    /// <summary>Sale lines from before costs were saved with the sale: their cost is today's cost price.</summary>
    public required int EstimatedCostLines { get; init; }

    /// <summary>Sale lines with no cost at all: counted at no cost, so the profit is overstated.</summary>
    public required int MissingCostLines { get; init; }

    public required ProductStockMovementDto Stock { get; init; }

    /// <summary>Days with sales, oldest first.</summary>
    public required IReadOnlyList<ProductSalesDayDto> Days { get; init; }

    /// <summary>All the sale lines in the period (<see cref="SaleLines"/> lists the newest 500).</summary>
    public required int SaleLineCount { get; init; }

    public required IReadOnlyList<ProductSaleLineDto> SaleLines { get; init; }

    public required IReadOnlyList<ProductPurchaseLineDto> PurchaseLines { get; init; }
}

/// <summary>The stock over the period, worked back from today's stock through the product history.</summary>
public sealed record ProductStockMovementDto
{
    public required decimal Opening { get; init; }

    public required decimal Received { get; init; }

    public required decimal Sold { get; init; }

    /// <summary>Units back from cancelled sales.</summary>
    public required decimal Returned { get; init; }

    public required decimal AdjustedIn { get; init; }

    public required decimal AdjustedOut { get; init; }

    public required decimal Closing { get; init; }
}

public sealed record ProductSalesDayDto
{
    /// <summary><c>yyyy-MM-dd</c>, local.</summary>
    public required string Date { get; init; }

    public required decimal Quantity { get; init; }

    public required decimal NetSales { get; init; }
}

public sealed record ProductSaleLineDto
{
    public required int ReceiptId { get; init; }

    public required string ReceiptNumber { get; init; }

    public required DateTime Date { get; init; }

    public string? Customer { get; init; }

    public required decimal Quantity { get; init; }

    public required decimal UnitPrice { get; init; }

    /// <summary>The line's share of what the customer paid, in the receipt's currency.</summary>
    public required decimal Total { get; init; }

    public required string CurrencyNotation { get; init; }
}

public sealed record ProductPurchaseLineDto
{
    public required int PurchaseId { get; init; }

    public required string Number { get; init; }

    public required DateTime Date { get; init; }

    public required string Supplier { get; init; }

    public required decimal Quantity { get; init; }

    public required decimal UnitCost { get; init; }

    public required decimal Total { get; init; }

    public required string CurrencyNotation { get; init; }
}
