using System;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class TcT2Engine
{
    [Theory]
    [InlineData("T2-070", PromotionStatus.Completed, false, true)]
    [InlineData("T2-071", PromotionStatus.Open, false, false)]
    [InlineData("T2-072", PromotionStatus.PendingApproval, false, false)]
    [InlineData("T2-073", PromotionStatus.Rejected, false, false)]
    [InlineData("T2-074", PromotionStatus.Open, true, true)]
    [InlineData("T2-075", PromotionStatus.PendingApproval, true, true)]
    [InlineData("T2-076", PromotionStatus.Rejected, true, true)]
    [InlineData("T2-077", PromotionStatus.Cancelled, true, false)]
    public void PromotionStatusRespectsSimulationMode(string tc, PromotionStatus status, bool includeOpen, bool applies)
    {
        var offer = Offer(code: tc, status: status);
        var result = Calculate(Order() with { IncludeOpen = includeOpen }, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
        {
            Rejected(result, offer, PromotionReason.PromotionInactive);
            Assert.Equal(0m, result.DiscountTotal);
        }
    }

    [Fact]
    public void T2_078_RejectsDayBeforeProgramStarts()
    {
        var offer = Offer();
        var result = Calculate(Order() with { Date = new(2026, 11, 30) }, offer);

        var rejected = Rejected(result, offer, PromotionReason.NotYetActive);
        Assert.Equal(ProgramStart, Assert.IsType<PromotionRejectionTrace>(rejected.Trace).EffectiveDate);
    }

    [Theory]
    [InlineData("T2-079", 2026, 12, 1, true)]
    [InlineData("T2-080", 2027, 1, 31, true)]
    [InlineData("T2-082", 2027, 2, 1, false)]
    public void ProgramDatesAreInclusiveAndEndDateCanBeDisabled(string tc, int year, int month, int day, bool useEndDate)
    {
        var offer = Offer(code: tc);
        offer.Program.PromoEndDate = useEndDate;
        var result = Calculate(Order() with { Date = new(year, month, day) }, offer);

        Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
    }

    [Fact]
    public void T2_081_RejectsDayAfterProgramEnds()
    {
        var offer = Offer();
        var result = Calculate(Order() with { Date = new(2027, 2, 1) }, offer);

        var rejected = Rejected(result, offer, PromotionReason.Expired);
        Assert.Equal(ProgramEnd, Assert.IsType<PromotionRejectionTrace>(rejected.Trace).EffectiveDate);
    }

    [Fact]
    public void T2_083_EnabledEndDateRequiresAValue()
    {
        var offer = Offer();
        offer.Program.ToDate = null;

        Rejected(Calculate(Order(), offer), offer, PromotionReason.ConfigurationError);
    }

    [Fact]
    public void T2_084_StatusRejectionPrecedesDateAndTierValidation()
    {
        var offer = Offer(tiers: [], status: PromotionStatus.Cancelled);
        offer.Program.ToDate = OrderDate.AddDays(-1);
        var result = Calculate(Order() with { IncludeOpen = true }, offer);

        Assert.Equal(PromotionReason.PromotionInactive, Assert.Single(result.Rejected).Reason);
        Assert.Empty(result.Applied);
    }

    [Fact]
    public void T2_085_CustomerFirstOrderIsEligible()
    {
        var offer = Offer();
        offer.Program.FirstOrderByCustomer = true;

        Assert.Equal(10_000m, OnlyAward(Calculate(Order(), offer), offer).Discount);
    }

    [Fact]
    public void T2_093_AllRequiresEveryChild()
    {
        var rule = new RuleNode("ALL",
            [Predicate("COMPANY", ["NPP1"]), Predicate("CUSTOMER_PRICE_CLASS", ["GOLD"])]);
        var offer = Offer(rule: rule);
        var order = Order() with
        {
            Attributes = Attributes(("COMPANY", ["NPP1"]), ("CUSTOMER", ["KH002"]), ("CUSTOMER_PRICE_CLASS", ["SILVER"]))
        };

        Rejected(Calculate(order, offer), offer, PromotionReason.RuleNotMatched);
    }

    [Fact]
    public void T2_094_NestedAnyUsesMatchingSecondBranch()
    {
        var any = new RuleNode("ANY", [Predicate("CUSTOMER", ["KH003"]), Predicate("CUSTOMER_PRICE_CLASS", ["GOLD"])]);
        var offer = Offer(rule: new("ALL", [Predicate("COMPANY", ["NPP1"]), any]));

        Assert.Equal(10_000m, OnlyAward(Calculate(Order(), offer), offer).Discount);
    }

    [Fact]
    public void T2_095_NotUsesEachCurrentProductLine()
    {
        var offer = Offer(PromoBy.P, type: PromotionType.L, tiers: [new(100_000, 10)], rule: new("NOT", [ProductRule()]));
        var result = Calculate(Order(Line(1, 1, 100_000), Line(2, 1, 100_000, Sp002)), offer);

        Assert.Equal(0m, result.LineDiscounts[1]);
        Assert.Equal(10_000m, result.LineDiscounts[2]);
    }

    [Fact]
    public void T2_096_GroupCountsOnlyRowsThatPassNot()
    {
        var offer = Offer(type: PromotionType.G, tiers: [new(100_000, 10_000)], rule: new("NOT", [ProductRule()]));
        var result = Calculate(Order(Line(1, 1, 100_000), Line(2, 1, 80_000, Sp002)), offer);

        Below(result, offer, PromotionReason.AmountBelowBreakpoint, 80_000, 100_000);
    }

    [Fact]
    public void T2_097_CustomerCodeOutsideOrderAttributesDoesNotMatch()
    {
        var offer = Offer(rule: Predicate("CUSTOMER", ["KH-KHONG-TON-TAI"]));
        var result = Calculate(Order(), offer);

        Rejected(result, offer, PromotionReason.RuleNotMatched);
        Assert.Equal(0m, result.DiscountTotal);
    }

    [Theory]
    [InlineData("T2-098", "IN", true)]
    [InlineData("T2-099", "NOT_IN", false)]
    public void CustomerGroupOperatorsCheckMembership(string tc, string op, bool applies)
    {
        var codes = op == "IN" ? new[] { "VIP", "TET" } : ["VIP"];
        var offer = Offer(type: PromotionType.L, rule: Predicate("CUSTOMER_GROUP", codes, op: op), code: tc);
        var order = Order() with { Attributes = Attributes(("CUSTOMER", ["KH004"]), ("CUSTOMER_GROUP", ["VIP"])) };
        var result = Calculate(order, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
            Rejected(result, offer, PromotionReason.RuleNotMatched);
    }

    [Fact]
    public void T2_100_MatchAcceptsExactCustomerPriceClass()
    {
        var offer = Offer(rule: Predicate("CUSTOMER_PRICE_CLASS", ["GOLD"], op: "MATCH"));

        Assert.Equal(10_000m, OnlyAward(Calculate(Order(), offer), offer).Discount);
    }

    [Fact]
    public void T2_107_ExistsRequiresMatchingAttribute()
    {
        var offer = Offer(rule: Predicate("CUSTOMER_PRICE_CLASS", ["GOLD"], op: "EXISTS"));
        var order = Order() with { Attributes = Attributes(("CUSTOMER", ["KH001"])) };

        Rejected(Calculate(order, offer), offer, PromotionReason.RuleNotMatched);
    }

    [Theory]
    [InlineData("T2-108", 7, true)]
    [InlineData("T2-109", 10, true)]
    [InlineData("T2-110", 11, false)]
    public void RuleDateRangeUsesInclusiveBounds(string tc, int day, bool applies)
    {
        var offer = Offer(rule: Predicate("DATE_RANGE", ["2026-12-07", "2026-12-10"]), code: tc);
        var result = Calculate(Order() with { Date = new(2026, 12, day) }, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
            Rejected(result, offer, PromotionReason.RuleNotMatched);
    }

    [Theory]
    [InlineData("T2-111", 7, true)]
    [InlineData("T2-112", 8, false)]
    public void WeekdayRuleUsesOrderDate(string tc, int day, bool applies)
    {
        var offer = Offer(rule: Predicate("DAY_OF_WEEK", ["MON"]), code: tc);
        var result = Calculate(Order() with { Date = new(2026, 12, day) }, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
            Rejected(result, offer, PromotionReason.RuleNotMatched);
    }

    [Theory]
    [InlineData("T2-113", 8, 0, "IN", true)]
    [InlineData("T2-114", 17, 0, "IN", true)]
    [InlineData("T2-115", 17, 1, "IN", false)]
    [InlineData("T2-116", null, null, "IN", false)]
    [InlineData("T2-117", 17, 1, "NOT_IN", true)]
    public void RuleTimeRangeUsesOrderTime(string tc, int? hour, int? minute, string op, bool applies)
    {
        var offer = Offer(rule: Predicate("TIME_OF_DAY", ["08:00", "17:00"], op: op), code: tc);
        var result = Calculate(Order() with { Time = hour.HasValue ? new TimeOnly(hour.Value, minute!.Value) : null }, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
            Rejected(result, offer, PromotionReason.RuleNotMatched);
    }

    private static RuleNode RequiredProducts() => new("MUST_HAVE",
        Values: [new(Code: "SP001", UomCode: "THUNG", Quantity: 1), new(Code: "SP015", UomCode: "HOP", Quantity: 1)]);

    [Theory]
    [InlineData("T2-118", 12, true)]
    [InlineData("T2-119", 11, false)]
    public void RequiredProductSumsConvertedQuantityAcrossLines(string tc, int secondQuantity, bool applies)
    {
        var offer = Offer(rule: RequiredProducts(), code: tc);
        var order = Order(Line(1, 12, 10_000), Line(2, secondQuantity, 10_000), Line(3, 1, 42_000, Sp015));
        var result = Calculate(order, offer);

        if (applies)
            Assert.Equal(10_000m, OnlyAward(result, offer).Discount);
        else
            Rejected(result, offer, PromotionReason.MustHaveMissing);
    }

    [Fact]
    public void T2_120_RequiresAllListedProducts()
    {
        var offer = Offer(rule: RequiredProducts());
        var order = Order(Line(1, 2, 240_000, unit: Carton));

        Rejected(Calculate(order, offer), offer, PromotionReason.MustHaveMissing);
    }

    [Fact]
    public void T2_121_InvalidLegacyRuleDoesNotPreventOtherAwards()
    {
        var a = Offer();
        a.Program.SetRules("""{"version":"1.0","root":{"type":"ALL","children":[""", "");
        var b = Offer(code: "B");
        var result = Calculate(Order(), a, b);

        Rejected(result, a, PromotionReason.ConfigurationError);
        Assert.Contains(result.Warnings, warning => warning.Reason == PromotionReason.ConfigurationError &&
            warning.ProgramCode == a.Program.Code);
        Assert.Equal(10_000m, OnlyAward(result, b).Discount);
    }
}
