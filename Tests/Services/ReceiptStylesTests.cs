using System.Text;
using Application.Services.Sales;
using Core.Entities.Configuration;
using Core.Entities.Sales;
using Core.Enum;
using Core.Printing;
using Infrastructure.Repositories.PrinterTransport;
using Xunit;

namespace Tests.Services;

/// <summary>The receipt styles: a style may change how a receipt looks, never what it says, and Classic stays the receipt shops already have.</summary>
public sealed class ReceiptStylesTests
{
    private readonly EscPosBuilder _builder = new();

    public static TheoryData<string> Styles => new(ReceiptStyles.All);

    private static StoreSettings Store(string? style, string name = "Corner Shop") => new()
    {
        StoreName = name, AddressLine1 = "Hamra St", AddressLine2 = "Beirut", Phone = "01 234 567", TaxId = "123456-601",
        ReceiptFooterMessage = "Come again", FooterLine1 = "No refunds", FooterLine2 = "", FooterLine3 = "Open daily", ReceiptStyle = style!,
    };

    /// <summary>One sale with every kind of line: weighed and discounted items, an exempt one, VAT with LBP, rounding, a split payment with a reference.</summary>
    private static Receipt FullReceipt()
    {
        var receipt = new Receipt("RCP-9", 1, null, 1, 18.55m, 1.10m, 2m, 16.50m, 1, 1)
        {
            TaxIncluded = true, TaxAmountLbp = 98450m, CustomerName = "Rana K", ChangeAmount = 3.50m,
            ReceiptDate = new DateTime(2026, 5, 1, 9, 30, 0, DateTimeKind.Utc),
            Currency = new Currency("US Dollar", 1f, true, true, "USD", "$"),
        };
        receipt.ReceiptItems.Add(new ReceiptItem(0, 1, "Shampoo", 2m, 7.30m, 0m) { DiscountAmount = 0.50m, TaxRate = 0.11m, LineTotal = 14.10m, VatTreatment = VatTreatment.Standard });
        receipt.ReceiptItems.Add(new ReceiptItem(0, 2, "Bread", 1.5m, 2.97m, 0m, null, "kg") { LineTotal = 4.45m, VatTreatment = VatTreatment.Exempt });
        receipt.ReceiptPayments.Add(new ReceiptPayment(1, 1, 10m, "W-123") { PaymentMethod = new PaymentMethod("Whish") });
        receipt.ReceiptPayments.Add(new ReceiptPayment(1, 2, 6.50m) { PaymentMethod = new PaymentMethod("Customer Debt") });
        return receipt;
    }

    private static string AllText(PrintDocument document) => string.Join("\n", document.Lines
        .Select(l => l.Cells is null ? $"{l.Text} {l.Right}" : string.Join(" ", l.Cells.Select(c => c.Text))));

    [Theory]
    [MemberData(nameof(Styles))]
    public void Every_style_prints_every_detail(string style)
    {
        var text = AllText(_builder.BuildReceiptDocument(FullReceipt(), Store(style)));

        string[] expected =
        [
            "Corner Shop", "Hamra St", "Beirut", "Phone: 01 234 567", "VAT No: 123456-601", // the shop
            "RCP-9", "2026-05-01", "Rana K", // the order carries the receipt's number, so there is no "Order #" line
            "Shampoo", "$7.30", "$14.10", "-$0.50", "Bread (E)", "1.5 kg", "$2.97", "$4.45",
            "Subtotal", "$18.55", "Discount (10.78%)", "-$2.00", "Adjustment", "-$0.05", "$16.50",
            "Total excl. VAT", "$15.40", "VAT 11%", "$1.10", "98,450 LBP", "E = no VAT", "Prices include VAT",
            "Whish", "$10.00", "Customer Debt", "$6.50", "W-123", "Change", "$3.50",
            "Come again", "No refunds", "Open daily",
        ];
        Assert.All(expected, part => Assert.Contains(part, text));
    }

    /// <summary>A sale that never got a receipt prints under its order number already; saying it twice would only confuse.</summary>
    [Theory]
    [InlineData("ORD-000007", 7)]
    [InlineData("RCP-1", 0)]
    public void The_order_number_is_left_out_when_it_says_nothing_new(string number, int orderId)
    {
        foreach (var style in ReceiptStyles.All)
        {
            var receipt = new Receipt(number, orderId, null, 1, 0, 0, 0, 0, 1, 1);
            Assert.DoesNotContain("Order #", AllText(_builder.BuildReceiptDocument(receipt, Store(style))));
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("classic")]
    [InlineData("a style from a newer version")]
    public void Classic_is_the_default_and_still_goes_out_as_text(string? style)
    {
        var job = _builder.BuildReceipt(FullReceipt(), Store(style));
        var text = Encoding.GetEncoding(437).GetString(job);

        Assert.DoesNotContain("\x1Dv0", text);
        Assert.Contains("TOTAL:                                    $16.50", text);
        Assert.Contains("  2 x $7.30                               $14.10", text);
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Every_style_prints_previews_and_saves_as_one_page(string style)
    {
        foreach (var arabic in new[] { false, true })
        {
            var document = _builder.BuildReceiptDocument(SampleReceipt.Create(11m, arabic), Store(style, arabic ? "سوبرماركت الأرز 24" : "Corner Shop"));

            var job = Encoding.Latin1.GetString(_builder.BuildPrintJob(document));
            Assert.Equal(style != ReceiptStyles.Classic || arabic, job.Contains("\x1Dv0")); // a picture, unless it is plain Classic
            Assert.EndsWith("\x1DV\x01", job);

            var pdf = Encoding.Latin1.GetString(_builder.BuildPdf(document));
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(pdf, @"/Type\s*/Page(?!s)"));

            var png = _builder.BuildPreviewImage(document);
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], png[..4]);
            Assert.Equal(576, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(16, 4)));
        }
    }

    [Fact]
    public void Compact_uses_the_least_paper()
    {
        int Height(string style)
        {
            var png = _builder.BuildPreviewImage(_builder.BuildReceiptDocument(FullReceipt(), Store(style)));
            return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(20, 4));
        }

        var compact = Height(ReceiptStyles.Compact);
        Assert.All(ReceiptStyles.All.Where(s => s != ReceiptStyles.Compact), s => Assert.True(Height(s) > compact, s));
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void Names_and_messages_of_any_length_still_print(string style)
    {
        var receipt = FullReceipt();
        receipt.ReceiptItems.First().ProductName = string.Concat(Enumerable.Repeat("Superlongword", 12));
        receipt.ReceiptItems.Last().ProductName = string.Join(' ', Enumerable.Repeat("عصير برتقال 500 مل", 12));
        var store = Store(style, new string('W', 200));
        store.ReceiptFooterMessage = string.Join(' ', Enumerable.Repeat("thank you", 50));
        receipt.ReceiptPayments.Clear();

        Assert.NotEmpty(_builder.BuildPrintJob(_builder.BuildReceiptDocument(receipt, store)));
    }

    /// <summary>Lebanese pound amounts take most of the line: the name moves above them, or it would be squeezed to a few letters a row.</summary>
    [Theory]
    [InlineData(ReceiptStyles.Compact)]
    [InlineData(ReceiptStyles.Table)]
    public void Wide_amounts_give_the_name_a_line_of_its_own(string style)
    {
        bool NameHasItsOwnLine(Receipt r) => _builder.BuildReceiptDocument(r, Store(style)).Lines.Any(l => l.Cells is null && l.Text == "Shampoo");
        var receipt = FullReceipt();
        Assert.False(NameHasItsOwnLine(receipt));

        receipt.Currency = new Currency("Lebanese Pound", 89500f, false, true, "LBP", "ل.ل");
        foreach (var item in receipt.ReceiptItems) (item.UnitPrice, item.LineTotal) = (1_250_000m, 11_250_000m);
        Assert.True(NameHasItsOwnLine(receipt));
    }

    /// <summary>A fitted line grows with a short text and breaks a long one, so its height says how it was set.</summary>
    [Fact]
    public void A_fitted_line_fills_the_paper_and_breaks_when_it_is_long()
    {
        using var renderer = new PrintRenderer();
        float Height(string text) => renderer.Layout([PrintLine.Plain(text) with { Look = new PrintLook { Fit = true, Size = 100, Spacing = 1 } }])[0].Height;

        Assert.Equal(100, Height("Cedar"));                                   // never past its size
        Assert.InRange(Height("Cedar Minimarket"), 60, 99);                   // one line, as wide as the paper
        Assert.True(Height("Abou Hassan Mini Market and Supplies") > 100);    // more than one line
    }

    [Theory]
    [MemberData(nameof(Styles))]
    public void A_shop_without_settings_and_an_empty_sale_still_print(string style)
    {
        var receipt = new Receipt("RCP-1", 1, null, 1, 0, 0, 0, 0, 1, 1);

        Assert.NotEmpty(_builder.BuildReceipt(receipt));
        Assert.NotEmpty(_builder.BuildReceipt(receipt, new StoreSettings { StoreName = "", ReceiptFooterMessage = "", FooterLine1 = "", FooterLine2 = "", ReceiptStyle = style }));
    }
}

/// <summary>Arabic mixed with digits and Latin letters: what lands on paper, left to right. Shaped in one go, "500" used to print as "005".</summary>
public sealed class TextRunsTests
{
    [Theory]
    [InlineData("Fresh milk 500 ml", "Fresh milk 500 ml")]
    [InlineData("حليب 500 مل", "{ مل}|500|{حليب }")]
    [InlineData("ل.ل1350000.00", "1350000.00|{ل.ل}")]
    [InlineData("هاتف: 01 234 567", "01 234 567|{هاتف: }")]
    [InlineData("Pepsi 330 مل", "Pepsi 330 |{مل}")]
    [InlineData("بندورة (E)", "(|E|{بندورة (}")]
    [InlineData("كولا-5", "5|{كولا-}")]
    public void Runs_come_out_in_paper_order(string text, string expected)
    {
        var runs = TextRuns.Visual(text).Select(r => r.RightToLeft ? $"{{{r.Text}}}" : r.Text);

        Assert.Equal(expected, string.Join("|", runs));
    }
}
