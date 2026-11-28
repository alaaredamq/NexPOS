using Core.Enum;
using Core.Vat;
using Xunit;

namespace Tests.Services;

/// <summary>VAT inside the prices (Lebanon: shelf prices include it): the rules the checkout records on every receipt.</summary>
public sealed class VatMathTests
{
    [Fact]
    public void The_vat_inside_a_standard_price_is_rate_over_one_plus_rate()
    {
        var vat = VatMath.Included([new VatLineInput(11.10m, VatTreatment.Standard)], 0m, 11m);

        Assert.Equal(1.10m, vat.Total); // 11.10 = 10.00 + 11%
        Assert.Equal(0.11m, vat.Lines[0].Rate);
        Assert.Equal(11.10m, vat.Lines[0].Paid);
    }

    [Theory]
    [InlineData(VatTreatment.ZeroRated)]
    [InlineData(VatTreatment.Exempt)]
    public void Zero_rated_and_exempt_lines_carry_no_vat(VatTreatment treatment)
    {
        var vat = VatMath.Included([new VatLineInput(20m, treatment)], 0m, 11m);

        Assert.Equal(0m, vat.Total);
        Assert.Equal(0m, vat.Lines[0].Rate);
        Assert.Equal(treatment, vat.Lines[0].Treatment);
    }

    [Fact]
    public void A_discount_is_shared_by_what_each_line_sells_for_and_the_shares_add_up_exactly()
    {
        // 30.00 standard + 10.00 exempt, 4.00 off: 3.00 comes off the standard line, 1.00 off the exempt one.
        var vat = VatMath.Included([new VatLineInput(30m, VatTreatment.Standard), new VatLineInput(10m, VatTreatment.Exempt)], 4m, 11m);

        Assert.Equal(27m, vat.Lines[0].Paid);
        Assert.Equal(9m, vat.Lines[1].Paid);
        Assert.Equal(Math.Round(27m * 0.11m / 1.11m, 2), vat.Total);
    }

    [Fact]
    public void Rounding_leftovers_of_the_discount_go_to_the_last_line()
    {
        var lines = new[] { new VatLineInput(1m, VatTreatment.Standard), new VatLineInput(1m, VatTreatment.Standard), new VatLineInput(1m, VatTreatment.Standard) };

        var vat = VatMath.Included(lines, 1m, 11m);

        Assert.Equal(2m, vat.Lines.Sum(l => l.Paid)); // 0.33 + 0.33 + 0.34 off: exactly 1.00
        Assert.Equal(0.66m, vat.Lines[2].Paid);
    }

    [Fact]
    public void A_total_raised_for_cash_rounding_carries_vat_too()
    {
        // 9.90 rounded up to 10.00 by the cashier: the VAT is the VAT inside the 10.00 paid.
        var vat = VatMath.Included([new VatLineInput(9.90m, VatTreatment.Standard)], -0.10m, 11m);

        Assert.Equal(10m, vat.Lines[0].Paid);
        Assert.Equal(0.99m, vat.Total);
    }

    [Fact]
    public void The_total_is_rounded_once_so_it_is_never_a_cent_off_the_sales_real_vat()
    {
        // Seven 1.00 lines: 0.0991 each, 0.10 rounded per line, 0.70 added up - but the sale's VAT is 0.6937, i.e. 0.69.
        var lines = Enumerable.Repeat(new VatLineInput(1m, VatTreatment.Standard), 7).ToList();

        var vat = VatMath.Included(lines, 0m, 11m);

        Assert.Equal(Math.Round(7m * 0.11m / 1.11m, 2), vat.Total); // 0.69, not 7 x 0.10
    }

    [Fact]
    public void Vat_added_on_top_is_the_rate_times_each_lines_net_after_its_discount_share()
    {
        // A supplier invoice: 30.00 standard + 10.00 exempt, 4.00 off, then 11% VAT on the standard line's 27.00.
        var vat = VatMath.Added([new VatLineInput(30m, VatTreatment.Standard), new VatLineInput(10m, VatTreatment.Exempt)], 4m, 11m);

        Assert.Equal(27m, vat.Lines[0].Paid);
        Assert.Equal(2.97m, vat.Lines[0].Vat);
        Assert.Equal(0m, vat.Lines[1].Vat);
        Assert.Equal(2.97m, vat.Total);
    }

    [Fact]
    public void Vat_added_on_top_is_rounded_once_for_the_whole_invoice()
    {
        // Three 0.05 lines: 0.0055 each, 0.01 per line, but 0.0165 = 0.02 for the invoice.
        var vat = VatMath.Added(Enumerable.Repeat(new VatLineInput(0.05m, VatTreatment.Standard), 3).ToList(), 0m, 11m);

        Assert.Equal(0.02m, vat.Total);
    }

    [Fact]
    public void A_product_setting_wins_over_its_category()
    {
        Assert.Equal(VatTreatment.Exempt, VatMath.Resolve(VatTreatment.Exempt, VatTreatment.Standard));
        Assert.Equal(VatTreatment.ZeroRated, VatMath.Resolve(null, VatTreatment.ZeroRated));
    }

    [Fact]
    public void An_empty_or_free_sale_has_no_vat()
    {
        Assert.Equal(0m, VatMath.Included([], 0m, 11m).Total);
        Assert.Equal(0m, VatMath.Included([new VatLineInput(5m, VatTreatment.Standard)], 5m, 11m).Total);
    }
}
