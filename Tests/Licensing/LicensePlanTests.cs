using Application.DTOs.Licensing;
using Common.Licensing;
using Xunit;

namespace Tests.Licensing;

/// <summary>The Basic / Pro plan: how it is written in the key, what the licence state makes of it, and what it costs.</summary>
public class LicensePlanTests : IDisposable
{
    private static readonly DateOnly Issued = new(2026, 10, 17);
    private static readonly DateOnly Until = new(2027, 10, 17);

    private readonly LicenseTestIssuer _issuer = new();
    private readonly InMemoryLicenseStorage _storage = new();

    public void Dispose() => _issuer.Dispose();

    private LicenseState State(bool enforce = true) =>
        LicenseServiceFactory.Create(_issuer, _storage, new FakeClock(new DateOnly(2026, 11, 15)), enforce: enforce).GetState();

    private static byte FormatVersionOf(string key)
    {
        Assert.True(Base32.TryDecode(string.Concat(key.Split('-').Skip(1)), out var raw));
        return raw[0];
    }

    // ---- the key ------------------------------------------------------------------------------

    [Fact]
    public void A_basic_key_round_trips_with_every_other_field()
    {
        var key = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, "متجر علاء", 0xDEADBEEF, plan: LicensePlan.Basic);

        var payload = LicenseCodec.Decode(key, _issuer.PublicKeySpki).Payload!;

        Assert.Equal(LicensePlan.Basic, payload.Plan);
        Assert.Equal(1, payload.Seats);
        Assert.Equal(LicenseKind.Full, payload.Kind);
        Assert.Equal("متجر علاء", payload.Customer);
        Assert.Equal(0xDEADBEEFu, payload.Serial);
        Assert.Equal(Until, payload.ValidUntil);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(4, 2)]
    public void A_pro_key_is_written_in_the_old_formats_so_installed_builds_still_accept_it(int seats, int version)
    {
        var key = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, seats: seats, plan: LicensePlan.Pro);

        Assert.Equal(version, FormatVersionOf(key));
        var payload = LicenseCodec.Decode(key, _issuer.PublicKeySpki).Payload!;
        Assert.Equal(LicensePlan.Pro, payload.Plan);
        Assert.Equal(seats, payload.Seats);
    }

    [Fact]
    public void A_basic_key_uses_the_new_format_so_a_build_without_plans_refuses_it_instead_of_running_pro()
    {
        var key = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, plan: LicensePlan.Basic);

        Assert.Equal(3, FormatVersionOf(key));
    }

    [Fact]
    public void Every_key_issued_before_plans_existed_is_pro()
    {
        // The default of the payload is what the old tools wrote: no plan at all.
        var key = LicenseCodec.Encode(new LicensePayload(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, 7, "Old Shop"), _issuer.PrivateKey);

        Assert.Equal(1, FormatVersionOf(key));
        Assert.Equal(LicensePlan.Pro, LicenseCodec.Decode(key, _issuer.PublicKeySpki).Payload!.Plan);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(255)]
    public void A_basic_key_can_cover_several_pcs(int seats)
    {
        var key = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, seats: seats, plan: LicensePlan.Basic);

        Assert.Equal(3, FormatVersionOf(key));
        var payload = LicenseCodec.Decode(key, _issuer.PublicKeySpki).Payload!;
        Assert.Equal(LicensePlan.Basic, payload.Plan);
        Assert.Equal(seats, payload.Seats);
    }

    [Fact]
    public void The_plan_cannot_be_changed_by_editing_the_key()
    {
        var key = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, plan: LicensePlan.Basic);

        Assert.True(Base32.TryDecode(string.Concat(key.Split('-').Skip(1)), out var raw));
        raw[raw.Length - 64 - 1] = (byte)LicensePlan.Pro; // the plan byte sits just before the signature
        var result = LicenseCodec.Decode(LicenseCodec.Canonicalize(Base32.Encode(raw)), _issuer.PublicKeySpki);

        Assert.False(result.Success);
        Assert.Equal(LicenseDecodeError.BadSignature, result.Error);
    }

    // ---- the licence state ----------------------------------------------------------------------

    [Fact]
    public void A_basic_licence_locks_the_pro_features_and_keeps_its_seats()
    {
        _storage.Text = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, seats: 3, plan: LicensePlan.Basic);

        var state = State();

        Assert.Equal(LicensePlan.Basic, state.Plan);
        Assert.True(state.AllowsSales);
        Assert.Equal(3, state.Seats);
        foreach (var feature in Enum.GetValues<ProFeature>()) Assert.False(state.Includes(feature));
    }

    [Fact]
    public void A_pro_licence_includes_everything_and_keeps_its_seats()
    {
        _storage.Text = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, seats: 3, plan: LicensePlan.Pro);

        var state = State();

        Assert.Equal(LicensePlan.Pro, state.Plan);
        Assert.Equal(3, state.Seats);
        foreach (var feature in Enum.GetValues<ProFeature>()) Assert.True(state.Includes(feature));
    }

    [Fact]
    public void No_licence_is_basic()
    {
        Assert.Equal(LicensePlan.Basic, State().Plan);
    }

    [Fact]
    public void A_debug_build_without_a_key_is_pro_but_a_basic_key_still_tries_basic()
    {
        Assert.Equal(LicensePlan.Pro, State(enforce: false).Plan);

        _storage.Text = _issuer.Issue(LicenseKind.Full, TestMachines.ShopPc, Issued, Until, plan: LicensePlan.Basic);
        Assert.Equal(LicensePlan.Basic, State(enforce: false).Plan);
    }

    // ---- the prices -----------------------------------------------------------------------------

    [Theory]
    [InlineData(LicensePlan.Basic, 1, false, 180)]
    [InlineData(LicensePlan.Basic, 2, false, 200)]
    [InlineData(LicensePlan.Basic, 1, true, 150)]
    [InlineData(LicensePlan.Pro, 1, false, 240)]
    [InlineData(LicensePlan.Pro, 4, false, 300)]
    [InlineData(LicensePlan.Pro, 2, true, 220)]
    public void A_years_licence_is_the_branch_price_plus_its_extra_pcs(LicensePlan plan, int pcs, bool furtherBranch, int dollars)
        => Assert.Equal(dollars, PlanPrices.Licence(plan, pcs, furtherBranch));
}
