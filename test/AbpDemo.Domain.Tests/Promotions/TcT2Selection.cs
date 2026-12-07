using System;
using System.Collections.Generic;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class TcT2Engine
{
    [Fact]
    public void T2_034_LineTiersDoNotPoolLinesForTheSameProduct()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(10, Gift: 3)], ProductRule());
        var result = Calculate(Order(Line(1, 6, 10_000), Line(2, 4, 10_000)), offer);

        Below(result, offer, PromotionReason.QuantityBelowBreakpoint, 6, 10);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Fact]
    public void T2_035_LineDiscountOnlyTouchesEligibleLine()
    {
        var offer = Offer(PromoBy.P, type: PromotionType.L, tiers: [new(100_000, 10)], rule: ProductRule());
        var result = Calculate(Order(Line(1, 1, 200_000), Line(2, 1, 300_000, Sp002)), offer);

        Assert.Equal(20_000m, result.LineDiscounts[1]);
        Assert.Equal(0m, result.LineDiscounts[2]);
    }

    [Fact]
    public void T2_036_GroupAmountSumsOnlyEligibleLines()
    {
        var offer = Offer(type: PromotionType.G, tiers: [new(100_000, 15_000)],
            rule: Predicate("PRODUCT_GROUP", ["TET"], "BASE"));
        var result = Calculate(Order(Line(1, 1, 60_000), Line(2, 1, 45_000, Sp015), Line(3, 1, 200_000, Sp005)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal((1m, 15_000m), (award.Times, award.Discount));
        Assert.Equal(105_000m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisAmount);
        Assert.Equal(0m, result.LineDiscounts[3]);
    }

    [Fact]
    public void T2_037_GroupQuantitySumsLinesInTheSameCountingUnit()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G, [new(10, Gift: 1, GiftProduct: Sp016)],
            Predicate("PRODUCT_GROUP", ["TET"], "THUNG"));
        var award = OnlyAward(Calculate(Order(Line(1, 120, 10_000), Line(2, 5, 240_000, Sp002, Carton)), offer), offer);

        var gift = Assert.Single(award.Gifts);
        Assert.Equal(10m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisValue);
        Assert.Equal(1m, award.Times);
        Assert.Equal((Packet, 1m), (gift.UomId, gift.Quantity));
    }

    [Fact]
    public void T2_038_DocumentAmountIncludesNonmatchingLinesOnceEligible()
    {
        var offer = Offer(PromoBy.P, tiers: [new(300_000, 10)], rule: Predicate("PRODUCT_GROUP", ["TET"], "BASE"));
        var award = OnlyAward(Calculate(Order(Line(1, 1, 100_000), Line(2, 1, 200_000, Sp005)), offer), offer);

        Assert.Equal(300_000m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisAmount);
        Assert.Equal(30_000m, award.Discount);
    }

    [Fact]
    public void T2_039_GiftsDoNotIncreaseDocumentAmount()
    {
        var gift = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(10, Gift: 5)]);
        var document = Offer(tiers: [new(150_000, 10_000)], code: "B");
        var result = Calculate(Order(Line(1, 10, 10_000)), document, gift);

        Assert.Equal(5m, GiftQuantity(result));
        var trace = Below(result, document, PromotionReason.AmountBelowBreakpoint, 100_000, 150_000);
        Assert.Equal(50_000m, trace.Required - trace.Actual);
        Assert.Equal(100_000m, result.SubTotal);
    }

    [Fact]
    public void T2_040_GiftsDoNotIncreaseDocumentQuantity()
    {
        var gift = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(9, Gift: 1)]);
        var document = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 1)], code: "B");
        var result = Calculate(Order(Line(1, 9, 10_000)), document, gift);

        Assert.Equal(1m, GiftQuantity(result));
        var trace = Below(result, document, PromotionReason.QuantityBelowBreakpoint, 9, 10);
        Assert.Equal(1m, trace.Required - trace.Actual);
    }

    [Fact]
    public void T2_041_ConvertsPurchasedBottlesToCartons()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(5, Gift: 6)], ProductRule("THUNG"));
        var award = OnlyAward(Calculate(Order(Line(1, 120, 10_000)), offer), offer);

        var gift = Assert.Single(award.Gifts);
        Assert.Equal(5m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisValue);
        Assert.Equal(1m, award.Times);
        Assert.Equal((Bottle, 6m), (gift.UomId, gift.Quantity));
    }

    [Fact]
    public void T2_042_BaseUsesTheProductsOwnBaseUnit()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(24, Gift: 2)], ProductRule());
        var award = OnlyAward(Calculate(Order(Line(1, 1, 240_000, unit: Carton)), offer), offer);

        var gift = Assert.Single(award.Gifts);
        Assert.Equal(24m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisValue);
        Assert.Equal(1m, award.Times);
        Assert.Equal((Bottle, 2m), (gift.UomId, gift.Quantity));
    }

    [Fact]
    public void T2_043_ConversionMayNotRoundUpIntoATier()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.L, [new(10, Gift: 1, GiftUnit: Carton)], ProductRule("THUNG"));
        var result = Calculate(Order(Line(1, 239, 10_000)), offer);

        Below(result, offer, PromotionReason.QuantityBelowBreakpoint, 239m / 24m, 10);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Fact]
    public void T2_044_GroupSkipsMatchingLineWithoutCountingUnit()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G, [new(2, Gift: 1)],
            Predicate("PRODUCT_GROUP", ["BEP"], "THUNG"));
        var order = Order(Line(1, 30, 10_000, Sp012), Line(2, 100, 10_000, Sp020));

        Below(Calculate(order, offer), offer, PromotionReason.QuantityBelowBreakpoint, 1, 2);
    }

    [Fact]
    public void T2_045_NoMatchingLineHasTheCountingUnit()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G, [new(1, Gift: 1)],
            Predicate("PRODUCT_GROUP", ["BEP"], "THUNG"));
        var result = Calculate(Order(Line(1, 30, 10_000, Sp020)), offer);

        Below(result, offer, PromotionReason.QuantityBelowBreakpoint, 0, 1);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Fact]
    public void T2_046_TypePrecedesPriority()
    {
        var line = Offer(type: PromotionType.L, code: "L");
        var group = Offer(type: PromotionType.G, code: "G");
        var document = Offer(code: "D");
        line.Program.PromoPriorityOrder = 900;
        group.Program.PromoPriorityOrder = 80;
        document.Program.PromoPriorityOrder = 1;

        var result = Calculate(Order(), document, group, line);

        AppliedInOrder(result, line, group, document);
        Assert.Equal(30_000m, result.DiscountTotal);
    }

    [Fact]
    public void T2_047_LowerPriorityNumberRunsFirst()
    {
        var a = Offer(type: PromotionType.L);
        var b = Offer(type: PromotionType.L, code: "B");
        a.Program.PromoPriorityOrder = 20;
        b.Program.PromoPriorityOrder = 10;

        AppliedInOrder(Calculate(Order(), a, b), b, a);
    }

    [Fact]
    public void T2_048_OlderProgramRunsFirstWhenPriorityTies()
    {
        var a = Offer(type: PromotionType.L, code: "Z-OLDER");
        var b = Offer(type: PromotionType.L, code: "A-NEWER");
        a.Program.CreationTime = OrderDate.ToDateTime(new TimeOnly(8, 0));
        b.Program.CreationTime = OrderDate.ToDateTime(new TimeOnly(8, 1));

        AppliedInOrder(Calculate(Order(), b, a), a, b);
    }

    [Fact]
    public void T2_049_ApplyOnlyProgramRunsBeforeNormalPriority()
    {
        var a = Offer(type: PromotionType.L);
        var b = Offer(type: PromotionType.L, code: "B");
        a.Program.ApplyOnlyThisPromo = true;
        a.Program.PromoPriorityOrder = 900;
        b.Program.PromoPriorityOrder = 1;

        var result = Calculate(Order(), b, a);

        AppliedInOrder(result, a);
        Rejected(result, b, PromotionReason.ExclusivityConflict);
    }

    [Fact]
    public void T2_050_ApplyOnlyDoesNotBlockOtherTypes()
    {
        var a = Offer(type: PromotionType.L, tiers: [new(50_000, 5_000)]);
        var b = Offer(type: PromotionType.G, tiers: [new(50_000, 5_000)], code: "B");
        var c = Offer(tiers: [new(50_000, 5_000)], code: "C");
        a.Program.ApplyOnlyThisPromo = true;

        var result = Calculate(Order(Line(1, 1, 50_000)), a, b, c);

        AppliedInOrder(result, a, b, c);
        Assert.Equal(15_000m, result.DiscountTotal);
    }

    [Fact]
    public void T2_051_ApplyOnlyProgramThatMissesTierDoesNotBlockNext()
    {
        var a = Offer(type: PromotionType.L, tiers: [new(200_000, 10_000)]);
        var b = Offer(type: PromotionType.L, tiers: [new(100_000, 10_000)], code: "B");
        a.Program.ApplyOnlyThisPromo = true;

        var result = Calculate(Order(Line(1, 1, 120_000)), a, b);

        Rejected(result, a, PromotionReason.AmountBelowBreakpoint);
        Assert.Equal(10_000m, OnlyAward(result, b).Discount);
    }

    [Theory]
    [InlineData("T2-052", false)]
    [InlineData("T2-053", true)]
    public void ExclusionIsBidirectional(string tc, bool declaredByLaterProgram)
    {
        var a = Offer(type: PromotionType.L, code: tc);
        var b = Offer(type: declaredByLaterProgram ? PromotionType.D : PromotionType.L, code: "B");
        a.Program.PromoPriorityOrder = 1;
        if (declaredByLaterProgram)
            b = b with { Exclusions = new HashSet<Guid> { a.Program.Id } };
        else
            a = a with { Exclusions = new HashSet<Guid> { b.Program.Id } };

        var result = Calculate(Order(), b, a);

        AppliedInOrder(result, a);
        Rejected(result, b, PromotionReason.Excluded);
    }

    [Fact]
    public void T2_054_IndependentStackProgramsAddTheirDiscounts()
    {
        var a = Offer();
        var b = Offer(tiers: [new(50_000, 20_000)], code: "B");

        var result = Calculate(Order(Line(1, 1, 150_000)), a, b);

        AppliedInOrder(result, a, b);
        Assert.Equal(30_000m, result.DiscountTotal);
        Assert.Equal(120_000m, result.NetTotal);
    }

    [Fact]
    public void T2_055_DeductionReducesBasisForLaterAmountTier()
    {
        var a = Offer(type: PromotionType.L, tiers: [new(50_000, 30_000)]);
        a.Program.DeductDiscountedAmountOfQuantity = true;
        var b = Offer(tiers: [new(100_000, 10_000)], code: "B");

        var result = Calculate(Order(Line(1, 1, 120_000)), b, a);

        var trace = Below(result, b, PromotionReason.AmountBelowBreakpoint, 90_000, 100_000);
        Assert.Equal(10_000m, trace.Required - trace.Actual);
    }

    [Fact]
    public void T2_056_NoDeductionKeepsLaterPercentBasisIntact()
    {
        var a = Offer(type: PromotionType.L, tiers: [new(50_000, 30_000)]);
        var b = Offer(PromoBy.P, tiers: [new(100_000, 10)], code: "B");

        var result = Calculate(Order(Line(1, 1, 120_000)), b, a);

        var award = OnlyAward(result, b);
        Assert.Equal(120_000m, Assert.IsType<PromotionAwardTrace>(award.Trace).BasisAmount);
        Assert.Equal(12_000m, award.Discount);
        Assert.Equal(78_000m, result.NetTotal);
    }

    [Fact]
    public void T2_057_MoneyDeductionDoesNotReduceQuantityBasis()
    {
        var a = Offer(type: PromotionType.L, tiers: [new(50_000, 20_000)]);
        a.Program.PromoPriorityOrder = 1;
        a.Program.DeductDiscountedAmountOfQuantity = true;
        var b = Offer(PromoBy.P, BreakBy.Q, PromotionType.L, [new(10, 10)], ProductRule(), "B");

        var award = OnlyAward(Calculate(Order(Line(1, 10, 10_000)), b, a), b);

        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        Assert.Equal((10m, 80_000m, 8_000m), (trace.BasisValue, trace.BasisAmount, award.Discount));
    }

    [Fact]
    public void T2_058_DiscountCanUseAllRemainingAmount()
    {
        var a = Offer(tiers: [new(50_000, 60_000)]);
        var b = Offer(tiers: [new(50_000, 40_000)], code: "B");

        var result = Calculate(Order(), a, b);

        Assert.Equal(40_000m, OnlyAward(result, b).Discount);
        Assert.Equal(100_000m, result.DiscountTotal);
        Assert.Equal(0m, result.NetTotal);
    }

    [Fact]
    public void T2_059_DiscountOneAboveRemainingAmountIsRejected()
    {
        var a = Offer(tiers: [new(50_000, 60_000)]);
        var b = Offer(tiers: [new(50_000, 40_001)], code: "B");

        var result = Calculate(Order(), a, b);

        Rejected(result, b, PromotionReason.DiscountExceedsAmount);
        Assert.Equal(60_000m, result.DiscountTotal);
        Assert.Equal(40_000m, result.NetTotal);
    }

    [Fact]
    public void T2_060_LineDiscountCannotBorrowFromOtherLines()
    {
        var offer = Offer(type: PromotionType.L, tiers: [new(30_000, 30_001)], rule: ProductRule());
        var result = Calculate(Order(Line(1, 1, 30_000), Line(2, 1, 100_000, Sp002)), offer);

        Rejected(result, offer, PromotionReason.DiscountExceedsAmount);
        Assert.Equal(0m, result.DiscountTotal);
    }

    [Fact]
    public void T2_061_BestDealIncludesGiftSalesValueWithDiscount()
    {
        var a = Offer(tiers: [new(50_000, 50_000)]);
        var b = Offer(PromoBy.AQ, tiers: [new(500_000, 5_000, 5)], code: "B");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;

        var result = Calculate(Order(Line(1, 1, 500_000)), a, b);

        AppliedInOrder(result, b);
        Rejected(result, a, PromotionReason.NotBestDeal);
        Assert.Equal(5m, GiftQuantity(result));
        Assert.Equal(5_000m, result.DiscountTotal);
        Assert.Equal(495_000m, result.NetTotal);
    }

    [Fact]
    public void T2_062_BestDealValuesCartonGiftInBaseUnits()
    {
        var a = Offer(tiers: [new(50_000, 200_000)]);
        var b = Offer(PromoBy.Q, tiers: [new(500_000, Gift: 1, GiftUnit: Carton)], code: "B");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;

        var result = Calculate(Order(Line(1, 1, 500_000)), a, b);

        Rejected(result, a, PromotionReason.NotBestDeal);
        var gift = Assert.Single(OnlyAward(result, b).Gifts);
        Assert.Equal((1m, 24m, Carton), (gift.Quantity, gift.BaseQuantity, gift.UomId));
    }

    [Fact]
    public void T2_063_ExclusivityGroupChoosesBetterOfferDespitePriority()
    {
        var a = Offer();
        var b = Offer(tiers: [new(50_000, 15_000)], code: "B");
        a.Program.ExclusivityGroupCode = b.Program.ExclusivityGroupCode = "TET";
        a.Program.PromoPriorityOrder = 1;
        b.Program.PromoPriorityOrder = 100;

        var result = Calculate(Order(), a, b);

        Assert.Equal(15_000m, OnlyAward(result, b).Discount);
        Rejected(result, a, PromotionReason.ExclusivityGroup);
    }

    [Fact]
    public void T2_064_EachExclusivityGroupHasItsOwnWinner()
    {
        var a = Offer();
        var b = Offer(tiers: [new(50_000, 20_000)], code: "B");
        a.Program.ExclusivityGroupCode = "TET";
        b.Program.ExclusivityGroupCode = "HÈ";

        var result = Calculate(Order(), a, b);

        AppliedInOrder(result, a, b);
        Assert.Equal(30_000m, result.DiscountTotal);
    }

    [Fact]
    public void T2_065_BestDealTieFollowsPriority()
    {
        var a = Offer(tiers: [new(50_000, 20_000)]);
        var b = Offer(tiers: [new(50_000, 20_000)], code: "B");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;
        a.Program.PromoPriorityOrder = 1;
        b.Program.PromoPriorityOrder = 2;

        var result = Calculate(Order(), b, a);

        AppliedInOrder(result, a);
        Rejected(result, b, PromotionReason.NotBestDeal);
    }

    [Fact]
    public void T2_066_ProgramCanWinBothSelectionGroups()
    {
        var a = Offer(tiers: [new(50_000, 30_000)]);
        var b = Offer(tiers: [new(50_000, 20_000)], code: "B");
        var c = Offer(code: "C");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;
        a.Program.ExclusivityGroupCode = c.Program.ExclusivityGroupCode = "X";

        var result = Calculate(Order(), b, c, a);

        AppliedInOrder(result, a);
        Rejected(result, b, PromotionReason.NotBestDeal);
        Rejected(result, c, PromotionReason.ExclusivityGroup);
    }

    [Fact]
    public void T2_067_IndependentStackOfferCanJoinBestDealWinner()
    {
        var a = Offer(tiers: [new(50_000, 20_000)]);
        var b = Offer(code: "B");
        var c = Offer(tiers: [new(50_000, 5_000)], code: "C");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;

        var result = Calculate(Order(), a, b, c);

        AppliedInOrder(result, a, c);
        Rejected(result, b, PromotionReason.NotBestDeal);
        Assert.Equal(25_000m, result.DiscountTotal);
    }

    [Fact]
    public void T2_068_QuotingBestDealDoesNotSpendSharedBudget()
    {
        var a = Offer(tiers: [new(50_000, 30_000)]);
        var b = Offer(tiers: [new(50_000, 40_000)], code: "B");
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;
        var budget = Budget(BudgetUnit.Amount, 40_000);
        Fund(budget.Budget.Id, a, b);

        var result = Engine.Calculate(Order(), [a, b], Resources(budgets: [budget]));

        AppliedInOrder(result, b);
        Rejected(result, a, PromotionReason.NotBestDeal);
        Assert.Equal(40_000m, result.DiscountTotal);
        Assert.Equal(40_000m, Assert.IsType<EngineCharge>(OnlyAward(result, b).Charge).Cost);
        Assert.Equal(40_000m, budget.Budget.RemainingBudget);
        Assert.Equal(0m, budget.Budget.UsedBudget);
    }

    [Fact]
    public void T2_069_BestDealFallsBackIfBudgetIsSpentBeforeItsTurn()
    {
        var stack = Offer(tiers: [new(50_000, 40_000)], code: "STACK");
        var a = Offer(tiers: [new(50_000, 30_000)]);
        var b = Offer(tiers: [new(50_000, 20_000)], code: "B");
        stack.Program.PromoPriorityOrder = 1;
        a.Program.PromoPriorityOrder = 2;
        b.Program.PromoPriorityOrder = 3;
        a.Program.SelectionMode = b.Program.SelectionMode = SelectionMode.BestDeal;
        var budget = Budget(BudgetUnit.Amount, 50_000);
        Fund(budget.Budget.Id, stack, a);

        var result = Engine.Calculate(Order(Line(1, 1, 150_000)), [b, a, stack], Resources(budgets: [budget]));

        AppliedInOrder(result, stack, b);
        Rejected(result, a, PromotionReason.BudgetExhausted);
        Charge(OnlyAward(result, stack), budget, 40_000);
        Assert.Equal(20_000m, OnlyAward(result, b).Discount);
        Assert.Equal(60_000m, result.DiscountTotal);
    }
}
