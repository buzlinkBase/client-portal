using ClientPortal.Core.Abstractions;
using ClientPortal.Core.Services.Billing.Pricing;
using ClientPortal.Domain.Entities;
using FluentAssertions;

namespace ClientPortal.Tests;

/// <summary>
/// Golden tests: each test feeds the inputs of a real client billing (samples in Documents\billings) and checks every figure printed on
/// it, to the centavo. Shortfall hours are given in whole minutes, because that is what the source sheets were computed from.
/// </summary>
public class BillingEngineGoldenTests
{
    private static readonly BillingEngine Engine = BillingEngine.Default;

    private static decimal Minutes(int minutes) => minutes / 60m;

    private static FeeRules Fees(decimal agencyFee, RoundingMode rounding = RoundingMode.FullPrecision, AgencyFeeMode mode = AgencyFeeMode.PercentOfBase) =>
        new(mode, agencyFee, TaxBase.AgencyFee, 0.12m, TaxBase.AgencyFee, 0.02m, rounding);

    private static PricedLine Line(PricedGroup group, string code) => group.Lines.Single(l => l.Code == code);

    [Fact]
    public void Waterfront_regular_contract_with_deductions()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.ContractDeduction), Fees(0.17m),
        [
            new("DS", "Day Shift - 12 hrs", 22, new RateInput(RateBasis.MonthlyPerHead, 33_271.625m), 15, new WorkTotals(RegularHours: 2640 - Minutes(14_089), OvertimeHours: 1320 - Minutes(7_082))),
            new("NS", "Night Shift - 12 hrs", 17, new RateInput(RateBasis.MonthlyPerHead, 35_049.125m), 15, new WorkTotals(RegularHours: 2040 - Minutes(3_473), OvertimeHours: 1020 - Minutes(1_911))),
        ]));

        var day = result.Groups[0];
        day.Required.Should().Be(new WorkTotals(330, 2640, 1320));
        Line(day, "contract").Amount.Should().Be(365_987.88m);
        Line(day, "less-regular").Amount.Should().Be(-21_702.03m);
        Line(day, "less-overtime").Amount.Should().Be(-10_908.78m);
        day.Base.Should().Be(333_377.06m);
        day.AgencyFee.Should().Be(56_674.10m);
        day.Vat.Should().Be(6_800.89m);
        day.Withholding.Should().Be(1_133.48m);
        day.Net.Should().Be(395_718.57m);

        var night = result.Groups[1];
        Line(night, "contract").Amount.Should().Be(297_917.56m);
        Line(night, "less-regular").Amount.Should().Be(-5_635.44m);
        Line(night, "less-overtime").Amount.Should().Be(-3_100.87m);
        night.Base.Should().Be(289_181.24m);
        night.AgencyFee.Should().Be(49_160.81m);
        night.Vat.Should().Be(5_899.30m);
        night.Withholding.Should().Be(983.22m);
        night.Net.Should().Be(343_258.14m);

        result.Base.Should().Be(622_558.31m);
        result.AgencyFee.Should().Be(105_834.91m);
        result.Vat.Should().Be(12_700.19m);
        result.Gross.Should().Be(741_093.41m);
        result.Withholding.Should().Be(2_116.70m);
        result.Net.Should().Be(738_976.71m);
        result.Sales.Should().Be(new VatSales(105_834.91m, 622_558.31m, 0, 12_700.19m));
    }

    [Fact]
    public void Waterfront_agwa_night_shift_with_missed_hours()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.ContractDeduction), Fees(0.17m),
            [new("NS", "Night Shift - 12 hrs", 3, new RateInput(RateBasis.MonthlyPerHead, 35_049.125m), 15, new WorkTotals(RegularHours: 272, OvertimeHours: 136))]));

        var night = result.Groups[0];
        night.Required.Should().Be(new WorkTotals(45, 360, 180));
        Line(night, "contract").Amount.Should().Be(52_573.69m);
        Line(night, "less-regular").Amount.Should().Be(-8_567.56m);
        Line(night, "less-overtime").Amount.Should().Be(-4_283.78m);
        result.Base.Should().Be(39_722.34m);
        result.AgencyFee.Should().Be(6_752.80m);
        result.Vat.Should().Be(810.34m);
        result.Gross.Should().Be(47_285.48m);
        result.Withholding.Should().Be(135.06m);
        result.Net.Should().Be(47_150.42m);
    }

    [Fact]
    public void Waterfront_augmentation_hours()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.HourlyActual), Fees(0.17m),
        [
            new("DS", "Day Shift", 0, new RateInput(RateBasis.MonthlyPerHead, 39_606.54m), Actual: new WorkTotals(RegularHours: 82, OvertimeHours: 20)),
            new("NS", "Night Shift", 0, new RateInput(RateBasis.MonthlyPerHead, 41_722.48m), Actual: new WorkTotals(RegularHours: 6)),
        ]));

        result.Groups[0].Lines.Single().Amount.Should().Be(11_221.85m);
        result.Groups[0].AgencyFee.Should().Be(1_907.72m);
        result.Groups[0].Vat.Should().Be(228.93m);
        result.Groups[0].Withholding.Should().Be(38.15m);
        result.Groups[0].Net.Should().Be(13_320.34m);
        result.Groups[1].Base.Should().Be(695.37m);
        result.Groups[1].Net.Should().Be(825.41m);

        result.Base.Should().Be(11_917.23m);
        result.AgencyFee.Should().Be(2_025.93m);
        result.Vat.Should().Be(243.11m);
        result.Gross.Should().Be(14_186.27m);
        result.Withholding.Should().Be(40.52m);
        result.Net.Should().Be(14_145.75m);
    }

    [Fact]
    public void Hospital_all_in_rate_with_fixed_agency_fee()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.ContractDeduction, Inclusive: true, HoursPerDay: 8),
            Fees(0, mode: AgencyFeeMode.FixedPerHeadMonthly),
        [
            new("DS", "Day Shift", 1, new RateInput(RateBasis.MonthlyPerHead, 36_195.72m, 5_513.26m), 15, new WorkTotals(RegularHours: 120)),
            new("NS", "Night Shift", 1, new RateInput(RateBasis.MonthlyPerHead, 38_199.40m, 5_822.20m), 15, new WorkTotals(RegularHours: 120)),
        ]));

        result.Groups[0].Gross.Should().Be(18_097.86m);
        result.Groups[0].AgencyFee.Should().Be(2_756.63m);
        result.Groups[0].Withholding.Should().Be(55.13m);
        result.Groups[0].Net.Should().Be(18_042.73m);
        result.Groups[1].Gross.Should().Be(19_099.70m);
        result.Groups[1].Withholding.Should().Be(58.22m);
        result.Groups[1].Net.Should().Be(19_041.48m);

        result.Base.Should().Be(30_849.70m);
        result.AgencyFee.Should().Be(5_667.73m);
        result.Vat.Should().Be(680.13m);
        result.Withholding.Should().Be(113.35m);
        result.Net.Should().Be(37_084.21m);
    }

    [Fact]
    public void K9_fixed_billing_rounded_each_step()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.Fixed, Inclusive: true),
            Fees(0, RoundingMode.RoundEachStep, AgencyFeeMode.FixedPerHeadMonthly),
        [
            new("DS", "Day Shift", 1, new RateInput(RateBasis.MonthlyPerHead, 41_404.04m, 3_770.74m)),
            new("NS", "Night Shift", 1, new RateInput(RateBasis.MonthlyPerHead, 43_511.94m, 4_071.76m)),
        ]));

        result.Groups[0].Base.Should().Be(18_590.41m);
        result.Groups[0].AgencyFee.Should().Be(1_885.37m);
        result.Groups[0].Vat.Should().Be(226.24m);
        result.Groups[0].Gross.Should().Be(20_702.02m);
        result.Groups[1].Base.Should().Be(19_475.78m);
        result.Groups[1].AgencyFee.Should().Be(2_035.88m);
        result.Groups[1].Vat.Should().Be(244.31m);
        result.Groups[1].Gross.Should().Be(21_755.97m);

        result.Gross.Should().Be(42_457.99m);
        result.Withholding.Should().Be(78.43m);
        result.Net.Should().Be(42_379.56m);
    }

    /// <summary>The Metro sheet computes the day shift in full precision and the night shift from per-day rates rounded first; both modes are pinned.</summary>
    [Fact]
    public void Metro_daily_rate_billing()
    {
        var day = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.DailyActual), Fees(0.20m),
            [new("DS", "Rate-Dayshift", 0, new RateInput(RateBasis.DailyPerHead, 1_129.78m), Actual: new WorkTotals(Days: 30))]));
        var night = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.DailyActual), Fees(0.20m, RoundingMode.RoundUnitRates),
            [new("NS", "Rate-Nightshift", 0, new RateInput(RateBasis.DailyPerHead, 1_194.79m), Actual: new WorkTotals(Days: 15))]));

        day.Base.Should().Be(33_893.40m);
        day.AgencyFee.Should().Be(6_778.68m);
        day.Vat.Should().Be(813.44m);
        day.Gross.Should().Be(41_485.52m);
        day.Withholding.Should().Be(135.57m);
        day.Net.Should().Be(41_349.95m);

        night.Base.Should().Be(17_921.85m);
        night.AgencyFee.Should().Be(3_584.40m);
        night.Vat.Should().Be(430.05m);
        night.Gross.Should().Be(21_936.30m);
        night.Withholding.Should().Be(71.69m);
        night.Net.Should().Be(21_864.61m);

        (day.Net + night.Net).Should().Be(63_214.56m);
    }

    [Fact]
    public void Sm_required_vs_actual_hours_rounded_each_step()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.RequiredVsActual), Fees(0.20m, RoundingMode.RoundEachStep),
        [
            new("DC", "Detachment Comm. - Day Shift", 1, new RateInput(RateBasis.MonthlyPerHead, 36_501.52m), 16, new WorkTotals(RegularHours: 128 - Minutes(1_994), OvertimeHours: 48)),
            new("DS", "Regular Guard - Day Shift", 13, new RateInput(RateBasis.MonthlyPerHead, 33_190.4754m), 16, new WorkTotals(RegularHours: 1664 + Minutes(3_607), OvertimeHours: 832 + Minutes(564))),
            new("NS", "Regular Guard - Night Shift", 11, new RateInput(RateBasis.MonthlyPerHead, 34_889.6745m), 16, new WorkTotals(RegularHours: 1408 - Minutes(24), OvertimeHours: 704 - Minutes(533))),
        ]));

        result.Groups[0].Required.Should().Be(new WorkTotals(16, 128, 64));
        result.Groups[1].Required.Should().Be(new WorkTotals(208, 1664, 832));
        result.Groups[2].Required.Should().Be(new WorkTotals(176, 1408, 704));
        Line(result.Groups[0], "contract").Amount.Should().Be(18_250.76m);
        Line(result.Groups[1], "contract").Amount.Should().Be(215_738.09m);
        Line(result.Groups[2], "contract").Amount.Should().Be(191_893.21m);
        Line(result.Groups[0], "add-less").Amount.Should().Be(-4_991.92m);
        Line(result.Groups[1], "add-less").Amount.Should().Be(6_409.14m);
        Line(result.Groups[2], "add-less").Amount.Should().Be(-899.70m);
        result.Groups.Select(g => g.Base).Should().Equal(13_258.84m, 222_147.23m, 190_993.51m);

        result.Base.Should().Be(426_399.58m);
        result.AgencyFee.Should().Be(85_279.92m);
        result.Vat.Should().Be(10_233.59m);
        result.Gross.Should().Be(521_913.09m);
        result.Withholding.Should().Be(1_705.60m);
        result.Net.Should().Be(520_207.49m);
    }

    [Fact]
    public void Sm_special_holiday_premium_statement()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.HolidayPremium), Fees(0.20m),
        [
            new("DC", "Detachment Comm. - Day Shift", 1, new RateInput(RateBasis.DailyPerHead, 286.57m), HolidayDays: 1),
            new("DS", "Regular Guard - Day Shift", 13, new RateInput(RateBasis.DailyPerHead, 260.52m), HolidayDays: 1),
            new("NS", "Regular Guard - Night Shift", 11, new RateInput(RateBasis.DailyPerHead, 275.55m), HolidayDays: 1),
        ]));

        result.Groups.Select(g => g.Base).Should().Equal(286.57m, 3_386.76m, 3_031.05m);
        result.Base.Should().Be(6_704.38m);
        result.AgencyFee.Should().Be(1_340.88m);
        result.Vat.Should().Be(160.91m);
        result.Gross.Should().Be(8_206.16m);
        result.Withholding.Should().Be(26.82m);
        result.Net.Should().Be(8_179.34m);
    }
}

public class BillingEngineRuleTests
{
    private static readonly BillingEngine Engine = BillingEngine.Default;
    private static readonly FeeRules TenPercent = new(AgencyFeeMode.PercentOfBase, 0.10m);

    private static PricedResult Contract(PricingMethod method, WorkTotals actual, decimal additionalOvertime = 0) =>
        Engine.Price(new PricingRequest(new PricingParams(method), TenPercent,
            [new("G", "Guard", 1, new RateInput(RateBasis.MonthlyPerHead, 36_000m), 15, actual, additionalOvertime)]));

    [Fact]
    public void Contract_deduction_does_not_bill_hours_beyond_the_requirement()
    {
        var result = Contract(PricingMethod.ContractDeduction, new WorkTotals(RegularHours: 130, OvertimeHours: 70));

        result.Base.Should().Be(18_000m);
        result.Groups[0].Lines.Should().ContainSingle();
    }

    [Fact]
    public void Contract_deduction_bills_approved_additional_overtime()
    {
        var result = Contract(PricingMethod.ContractDeduction, new WorkTotals(RegularHours: 120, OvertimeHours: 60), additionalOvertime: 10);

        result.Base.Should().Be(19_000m); // hourly = 36,000 / 30 / 12 = 100
    }

    [Fact]
    public void Contract_with_no_attendance_deducts_the_whole_requirement()
    {
        Contract(PricingMethod.ContractDeduction, WorkTotals.None).Base.Should().Be(0m);
    }

    [Fact]
    public void Required_vs_actual_bills_extra_hours()
    {
        Contract(PricingMethod.RequiredVsActual, new WorkTotals(RegularHours: 125, OvertimeHours: 60)).Base.Should().Be(18_500m);
    }

    [Fact]
    public void Inclusive_percentage_rate_splits_back_into_personnel_fee_and_vat()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.Fixed, Inclusive: true), new FeeRules(AgencyFeeMode.PercentOfBase, 0.20m),
            [new("G", "Guard", 1, new RateInput(RateBasis.MonthlyPerHead, 2 * 12_240m))]));

        result.Base.Should().Be(10_000m);
        result.AgencyFee.Should().Be(2_000m);
        result.Vat.Should().Be(240m);
        result.Gross.Should().Be(12_240m);
    }

    [Fact]
    public void Vat_and_withholding_on_the_total()
    {
        var result = Engine.Price(new PricingRequest(new PricingParams(PricingMethod.HourlyActual),
            new FeeRules(AgencyFeeMode.PercentOfBase, 0.10m, TaxBase.Total, 0.12m, TaxBase.Total, 0.02m),
            [new("G", "Guard", 0, new RateInput(RateBasis.Hourly, 100m), Actual: new WorkTotals(RegularHours: 10))]));

        result.Base.Should().Be(1_000m);
        result.Vat.Should().Be(132m);
        result.Withholding.Should().Be(22m);
        result.Net.Should().Be(1_210m);
        result.Sales.Should().Be(new VatSales(1_100m, 0, 0, 132m));
    }

    [Fact]
    public void Daily_actual_prices_overtime_holiday_and_night_differential()
    {
        var result = Engine.Price(new PricingRequest(
            new PricingParams(PricingMethod.DailyActual, OvertimeMultiplier: 1.25m, HolidayMultiplier: 2m, NightDiffRate: 0.10m), new FeeRules(AgencyFeeMode.None),
            [new("G", "Guard", 1, new RateInput(RateBasis.DailyPerHead, 1_200m), Actual: new WorkTotals(Days: 10, OvertimeHours: 4, HolidayHours: 8, NightDiffHours: 20))]));

        // hourly = 100: 12,000 + 4 x 125 + 8 x 200 + 20 x 10
        result.Base.Should().Be(14_300m);
    }

    [Fact]
    public void Fixed_agency_fee_requires_the_fee_on_the_rate()
    {
        var act = () => Engine.Price(new PricingRequest(new PricingParams(PricingMethod.Fixed), new FeeRules(AgencyFeeMode.FixedPerHeadMonthly),
            [new("G", "Guard", 1, new RateInput(RateBasis.MonthlyPerHead, 10_000m))]));

        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void Invalid_format_settings_are_refused()
    {
        var act = () => Engine.Price(new PricingRequest(new PricingParams(PricingMethod.Fixed, CutoffsPerMonth: 0), TenPercent, []));

        act.Should().Throw<PortalException>();
    }
}
