using System;
using System.Linq;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class TcT2Engine
{
    private static EngineBudget Budget(BudgetUnit unit, decimal remaining, decimal used = 0,
        BudgetStatus status = BudgetStatus.Completed, BudgetAllocationTarget target = BudgetAllocationTarget.Company,
        DateOnly? from = null, DateOnly? to = null, params PromotionBudgetAllocation[] allocations)
    {
        var budget = new PromotionBudget(Guid.NewGuid())
        {
            Code = "NS-T2", Description = "Ưu đãi tháng 12",
            ApplyFor = unit, AllocateTo = target, Status = status,
            FromDate = from ?? ProgramStart, ToDate = to ?? ProgramEnd,
            TotalBudget = remaining + used, UsedBudget = used, RemainingBudget = remaining
        };
        foreach (var allocation in allocations)
            allocation.PromotionBudgetId = budget.Id;

        return new(budget, allocations);
    }

    private static void Fund(Guid budgetId, params EngineOffer[] offers)
    {
        foreach (var tier in offers.SelectMany(offer => offer.Breaks))
            tier.PromotionBudgetId = budgetId;
    }

    private static EngineResult CalculateFunded(EngineOrder order, EngineBudget budget, params EngineOffer[] offers)
    {
        Fund(budget.Budget.Id, offers);
        return Engine.Calculate(order, offers, Resources(budgets: [budget]));
    }

    private static EngineCharge Charge(EngineAward award, EngineBudget budget, decimal cost)
    {
        var charge = Assert.IsType<EngineCharge>(award.Charge);
        Assert.Equal(budget.Budget.Id, charge.BudgetId);
        Assert.Equal(cost, charge.Cost);
        return charge;
    }

    private static PromotionBudgetRejection BudgetTrace(EngineResult result, EngineOffer offer)
    {
        var rejection = Rejected(result, offer, PromotionReason.BudgetExhausted);
        return Assert.IsType<PromotionBudgetRejection>(rejection.Trace?.Budget);
    }

    private static PromotionBudgetRejection BudgetBelow(EngineResult result, EngineOffer offer,
        decimal available, decimal required)
    {
        var trace = BudgetTrace(result, offer);
        Assert.Equal(available, trace.Available);
        Assert.Equal(required, trace.Required);
        return trace;
    }

    [Fact]
    public void T2_122_AmountBudgetChargesFinalCappedDiscount()
    {
        var offer = Offer(PromoBy.P, tiers: [new(50_000, 20, Cap: 30_000)]);
        var budget = Budget(BudgetUnit.Amount, 30_000);
        var result = CalculateFunded(Order(Line(1, 1, 200_000)), budget, offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(40_000m, Assert.IsType<PromotionAwardTrace>(award.Trace).UncappedDiscount);
        Assert.Equal(30_000m, award.Discount);
        Charge(award, budget, 30_000);
    }

    [Fact]
    public void T2_123_BudgetOneBelowNeededAmountReportsExactShortfall()
    {
        var offer = Offer(tiers: [new(50_000, 30_000)]);
        var budget = Budget(BudgetUnit.Amount, 29_999);
        var result = CalculateFunded(Order(), budget, offer);

        var trace = BudgetBelow(result, offer, 29_999, 30_000);
        Assert.Equal(1m, trace.Required - trace.Available);
        Assert.Equal("NS-T2", trace.Code);
    }

    [Fact]
    public void T2_124_QuantityBudgetChargesEachGiftUnit()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3)]);
        var budget = Budget(BudgetUnit.Quantity, 6);
        var result = CalculateFunded(Order(Line(1, 20, 10_000)), budget, offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(6m, Assert.Single(award.Gifts).Quantity);
        Charge(award, budget, 6);
    }

    [Fact]
    public void T2_125_QuantityBudgetOneGiftShortRejectsAward()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3)]);
        var budget = Budget(BudgetUnit.Quantity, 5);
        var result = CalculateFunded(Order(Line(1, 20, 10_000)), budget, offer);

        Assert.Equal(0m, GiftQuantity(result));
        BudgetBelow(result, offer, 5, 6);
    }

    [Fact]
    public void T2_126_PortionBudgetCountsOccurrencesAcrossTiers()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3), new(9, Gift: 1)]);
        var budget = Budget(BudgetUnit.Portion, 2);
        var result = CalculateFunded(Order(Line(1, 19, 10_000)), budget, offer);

        Assert.Collection(Assert.Single(result.Applied).Awards,
            high =>
            {
                Assert.Equal(offer.Breaks[0].Id, high.BreakId);
                Charge(high, budget, 1);
            },
            low =>
            {
                Assert.Equal(offer.Breaks[1].Id, low.BreakId);
                Charge(low, budget, 1);
            });
        Assert.Equal(4m, GiftQuantity(result));
    }

    [Theory]
    [InlineData("T2-127", PromoBy.A, 100_000, 10_000, 400_000)]
    [InlineData("T2-128", PromoBy.P, 50_000, 5, 200_000)]
    public void PortionBudgetChargesOneForMoneyOnlyAward(string tc, PromoBy promo, int threshold, int discount, int price)
    {
        var offer = Offer(promo, tiers: [new(threshold, discount)], code: tc);
        var budget = Budget(BudgetUnit.Portion, 1);
        var result = CalculateFunded(Order(Line(1, 1, price)), budget, offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(10_000m, award.Discount);
        Charge(award, budget, 1);
    }

    [Theory]
    [InlineData("T2-129", BudgetUnit.Amount, 20, 12_000, 3, 12_000, 6)]
    [InlineData("T2-130", BudgetUnit.Quantity, 20, 12_000, 3, 6, 6)]
    [InlineData("T2-131", BudgetUnit.Portion, 30, 10_000, 1, 3, 3)]
    public void MixedAwardChargesOnlyTheBudgetUnit(string tc, BudgetUnit unit, int orderQuantity, int discount,
        int giftPerTier, int budgetCost, int gifts)
    {
        var offer = Offer(PromoBy.AQ, BreakBy.Q, tiers: [new(10, discount, giftPerTier)], code: tc);
        var budget = Budget(unit, budgetCost);
        var award = OnlyAward(CalculateFunded(Order(Line(1, orderQuantity, 10_000)), budget, offer), offer);

        Assert.Equal(discount, award.Discount);
        Assert.Equal(gifts, Assert.Single(award.Gifts).Quantity);
        Charge(award, budget, budgetCost);
    }

    [Theory]
    [InlineData("T2-132", PromoBy.A, 10_000, 0, BudgetUnit.Quantity)]
    [InlineData("T2-133", PromoBy.P, 10, 0, BudgetUnit.Quantity)]
    [InlineData("T2-134", PromoBy.Q, 0, 1, BudgetUnit.Amount)]
    public void IncompatibleBudgetUnitIsRejectedWithADiagnostic(string tc, PromoBy promo, int discount, int gift, BudgetUnit unit)
    {
        var offer = Offer(promo, tiers: [new(50_000, discount, gift)], code: tc);
        var budget = Budget(unit, 100);
        var result = CalculateFunded(Order(), budget, offer);

        Assert.Empty(result.Applied);
        Assert.Equal(0m, result.DiscountTotal);
        Assert.Equal(0m, GiftQuantity(result));
        Assert.Equal(BudgetRejectionCause.WrongUnit, BudgetTrace(result, offer).Cause);
    }

    [Fact]
    public void T2_135_OpenBudgetCannotBeCharged()
    {
        var offer = Offer();
        var budget = Budget(BudgetUnit.Amount, 100_000, status: BudgetStatus.Open);
        var result = CalculateFunded(Order(), budget, offer);

        Assert.Equal(0m, result.DiscountTotal);
        Assert.Equal(BudgetRejectionCause.Open, BudgetTrace(result, offer).Cause);
    }

    [Fact]
    public void T2_136_BudgetHasNotStartedAtOrderDate()
    {
        var offer = Offer();
        var budget = Budget(BudgetUnit.Amount, 100_000, from: new(2026, 12, 8));

        var trace = BudgetTrace(CalculateFunded(Order(), budget, offer), offer);
        Assert.Equal(BudgetRejectionCause.NotStarted, trace.Cause);
    }

    [Theory]
    [InlineData("T2-137", 7)]
    [InlineData("T2-138", 9)]
    public void BudgetDatesIncludeStartAndEnd(string tc, int orderDay)
    {
        var offer = Offer(code: tc);
        var budget = Budget(BudgetUnit.Amount, 10_000, from: new(2026, 12, 7), to: new(2026, 12, 9));
        var result = CalculateFunded(Order() with { Date = new(2026, 12, orderDay) }, budget, offer);

        Charge(OnlyAward(result, offer), budget, 10_000);
    }

    [Fact]
    public void T2_139_BudgetExpiredBeforeOrderDate()
    {
        var offer = Offer();
        var budget = Budget(BudgetUnit.Amount, 100_000, to: new(2026, 12, 9));
        var result = CalculateFunded(Order() with { Date = new(2026, 12, 10) }, budget, offer);

        Assert.Equal(BudgetRejectionCause.Expired, BudgetTrace(result, offer).Cause);
    }

    [Fact]
    public void T2_140_MissingBudgetReportsReferencedId()
    {
        var offer = Offer();
        var missingId = Guid.NewGuid();
        Fund(missingId, offer);

        var trace = BudgetTrace(Calculate(Order(), offer), offer);
        Assert.Equal(BudgetRejectionCause.MissingBudget, trace.Cause);
        Assert.Equal(missingId, trace.BudgetId);
    }

    [Fact]
    public void T2_141_UsedBudgetCannotPayEvenOneDong()
    {
        var offer = Offer(tiers: [new(50_000, 1)]);
        var budget = Budget(BudgetUnit.Amount, 0, used: 100_000);

        BudgetBelow(CalculateFunded(Order(), budget, offer), offer, 0, 1);
    }

    [Fact]
    public void T2_142_DistributorAllocationCanRunOutBeforeTotalBudget()
    {
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
        {
            CompanyId = Company, AllocatedAmount = 40_000, UsedAmount = 10_001
        };
        var budget = Budget(BudgetUnit.Amount, 100_000, allocations: [allocation]);
        var offer = Offer(tiers: [new(50_000, 30_000)]);

        var result = CalculateFunded(Order(), budget, offer);

        var trace = BudgetBelow(result, offer, 29_999, 30_000);
        Assert.Equal(Company, trace.TargetId);
    }

    [Fact]
    public void T2_143_ExactSalespersonAllocationCoversCharge()
    {
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
        {
            SalesPersonId = SalesPerson, AllocatedAmount = 50_000, UsedAmount = 20_000
        };
        var budget = Budget(BudgetUnit.Amount, 100_000, target: BudgetAllocationTarget.Salesperson, allocations: [allocation]);
        var offer = Offer(tiers: [new(50_000, 30_000)]);

        var award = OnlyAward(CalculateFunded(Order(), budget, offer), offer);

        Assert.Equal(allocation.Id, Charge(award, budget, 30_000).AllocationId);
    }

    [Fact]
    public void T2_144_AllocationForAnotherDistributorDoesNotCoverOrder()
    {
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
        {
            CompanyId = OtherCompany, AllocatedAmount = 100_000
        };
        var budget = Budget(BudgetUnit.Amount, 100_000, allocations: [allocation]);
        var offer = Offer(tiers: [new(50_000, 30_000)]);

        var trace = BudgetTrace(CalculateFunded(Order(), budget, offer), offer);
        Assert.Equal(BudgetRejectionCause.MissingAllocation, trace.Cause);
        Assert.Equal(Company, trace.TargetId);
        Assert.Equal(30_000m, trace.Required);
    }

    [Fact]
    public void T2_145_NoAllocationsMeansSharedBudgetPays()
    {
        var budget = Budget(BudgetUnit.Amount, 30_000);
        var offer = Offer(tiers: [new(50_000, 30_000)]);
        var award = OnlyAward(CalculateFunded(Order(), budget, offer), offer);

        Assert.Null(Charge(award, budget, 30_000).AllocationId);
    }

    [Fact]
    public void T2_146_StackedOffersSpendSharedBudgetInOrder()
    {
        var budget = Budget(BudgetUnit.Amount, 50_000);
        var a = Offer(tiers: [new(50_000, 30_000)]);
        var b = Offer(tiers: [new(50_000, 30_000)], code: "B");
        a.Program.PromoPriorityOrder = 1;

        var result = CalculateFunded(Order(Line(1, 1, 200_000)), budget, b, a);

        AppliedInOrder(result, a);
        Charge(OnlyAward(result, a), budget, 30_000);
        BudgetBelow(result, b, 20_000, 30_000);
    }

    [Fact]
    public void T2_147_RejectedLaterTierDoesNotSpendEarlierTierBudget()
    {
        var budget = Budget(BudgetUnit.Quantity, 4);
        var a = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3), new(9, Gift: 2)]);
        var b = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(19, Gift: 4)], code: "B");
        a.Program.PromoPriorityOrder = 1;

        var result = CalculateFunded(Order(Line(1, 19, 10_000)), budget, a, b);

        Rejected(result, a, PromotionReason.BudgetExhausted);
        var award = OnlyAward(result, b);
        Assert.Equal(4m, Assert.Single(award.Gifts).Quantity);
        Charge(award, budget, 4);
    }

    [Fact]
    public void T2_149_GlobalBalanceLimitsLargerAllocation()
    {
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
        {
            CompanyId = Company, AllocatedAmount = 40_000
        };
        var budget = Budget(BudgetUnit.Amount, 20_000, used: 80_000, allocations: [allocation]);
        var offer = Offer(tiers: [new(50_000, 30_000)]);

        var result = CalculateFunded(Order(), budget, offer);

        Rejected(result, offer, PromotionReason.BudgetExhausted);
        Assert.Equal(0m, result.DiscountTotal);
    }

    [Fact]
    public void T2_150_AllocationForDifferentSalespersonDoesNotCoverOrder()
    {
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
        {
            SalesPersonId = OtherSalesPerson, AllocatedAmount = 100_000
        };
        var budget = Budget(BudgetUnit.Amount, 100_000, target: BudgetAllocationTarget.Salesperson, allocations: [allocation]);
        var offer = Offer(tiers: [new(50_000, 30_000)]);

        var result = CalculateFunded(Order(), budget, offer);

        Assert.Empty(result.Applied);
        var trace = BudgetTrace(result, offer);
        Assert.Equal(BudgetRejectionCause.MissingAllocation, trace.Cause);
        Assert.Equal(SalesPerson, trace.TargetId);
    }

    private static EngineOffer CartonGift() => Offer(PromoBy.Q, tiers: [new(100_000, Gift: 1, GiftUnit: Carton)]);

    [Fact]
    public void T2_151_ExactStockInBaseUnitCoversCarton()
    {
        var offer = CartonGift();
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp001, 24)]));

        var gift = Assert.Single(OnlyAward(result, offer).Gifts);
        Assert.Equal((Carton, 1m, 24m), (gift.UomId, gift.Quantity, gift.BaseQuantity));
        Assert.DoesNotContain(result.Warnings, warning => warning.Reason == PromotionReason.OutOfStock);
    }

    [Theory]
    [InlineData("T2-152", true, 23)]
    [InlineData("T2-153", false, 0)]
    public void GiftOnlyOfferWithoutEnoughStockIsRejected(string tc, bool carton, int available)
    {
        var offer = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 1, GiftUnit: carton ? Carton : Bottle)], code: tc);
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp001, available)]));

        Rejected(result, offer, PromotionReason.OutOfStock);
        Assert.Contains(new EngineWarning(PromotionReason.OutOfStock, offer.Program.Code, Sp001.Id), result.Warnings);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Fact]
    public void T2_154_SpecifiedWarehouseMayNotBorrowStock()
    {
        var offer = CartonGift();
        offer.FreeItems[0].WarehouseId = Warehouse;
        var stock = Resources([Stock(Sp001, 23), Stock(Sp001, 30, OtherWarehouse)]);

        Rejected(Engine.Calculate(Order(), [offer], stock), offer, PromotionReason.OutOfStock);
    }

    [Fact]
    public void T2_155_UnspecifiedWarehouseCombinesStockInSameCompany()
    {
        var offer = CartonGift();
        var a = Stock(Sp001, 12);
        var b = Stock(Sp001, 12, OtherWarehouse);

        var result = Engine.Calculate(Order(), [offer], Resources([a, b]));

        var gifts = OnlyAward(result, offer).Gifts;
        Assert.Equal(2, gifts.Count);
        Assert.All(gifts, gift => Assert.Equal(Carton, gift.UomId));
        Assert.Equal(1m, gifts.Sum(gift => gift.Quantity));
        Assert.Equal(12m, Assert.Single(gifts, gift => gift.StockId == a.Id).BaseQuantity);
        Assert.Equal(12m, Assert.Single(gifts, gift => gift.StockId == b.Id).BaseQuantity);
    }

    [Fact]
    public void T2_156_UnspecifiedWarehouseDoesNotUseOtherCompanyStock()
    {
        var offer = CartonGift();
        var stock = Resources([Stock(Sp001, 23), Stock(Sp001, 100, OtherWarehouse, OtherCompany)]);

        Rejected(Engine.Calculate(Order(), [offer], stock), offer, PromotionReason.OutOfStock);
    }

    [Fact]
    public void T2_157_GiftOnlyOfferPreservesOtherInStockGift()
    {
        var offer = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 1, GiftProduct: Sp009)]);
        offer = offer with { FreeItems = [.. offer.FreeItems, Gift(offer.Breaks[0], Sp001, 2)] };
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp009, 0), Stock(Sp001, 2)]));

        var gift = Assert.Single(OnlyAward(result, offer).Gifts);
        Assert.Equal((Sp001.Id, Bottle, 2m), (gift.ProductId, gift.UomId, gift.Quantity));
        Assert.Contains(new EngineWarning(PromotionReason.OutOfStock, offer.Program.Code, Sp009.Id), result.Warnings);
    }

    [Fact]
    public void T2_158_MixedOfferKeepsCashDiscountWhenGiftIsOutOfStock()
    {
        var offer = Offer(PromoBy.AQ, tiers: [new(150_000, 15_000, 1, GiftProduct: Sp009)]);
        var result = Engine.Calculate(Order(Line(1, 1, 150_000)), [offer], Resources([Stock(Sp009, 0)]));

        var award = OnlyAward(result, offer);
        Assert.Equal(15_000m, award.Discount);
        Assert.Equal(135_000m, result.NetTotal);
        Assert.Empty(award.Gifts);
        Assert.Contains(new EngineWarning(PromotionReason.OutOfStock, offer.Program.Code, Sp009.Id), result.Warnings);
    }

    [Fact]
    public void T2_159_QuantityBudgetChargesOnlyGiftThatCanBeFulfilled()
    {
        var offer = Offer(PromoBy.AQ, tiers: [new(100_000, 10_000, 1, GiftProduct: Sp009)]);
        offer = offer with { FreeItems = [.. offer.FreeItems, Gift(offer.Breaks[0], Sp001, 2)] };
        var budget = Budget(BudgetUnit.Quantity, 3);
        Fund(budget.Budget.Id, offer);
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp009, 0), Stock(Sp001, 2)], budget));

        var award = OnlyAward(result, offer);
        var gift = Assert.Single(award.Gifts);
        Assert.Equal((Sp001.Id, Bottle, 2m), (gift.ProductId, gift.UomId, gift.Quantity));
        Charge(award, budget, 2);
        Assert.Contains(new EngineWarning(PromotionReason.OutOfStock, offer.Program.Code, Sp009.Id), result.Warnings);
    }

    [Fact]
    public void T2_160_StackedOffersCannotReserveSameStockTwice()
    {
        var a = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 3)]);
        var b = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 3)], code: "B");
        a.Program.PromoPriorityOrder = 1;
        var result = Engine.Calculate(Order(), [b, a], Resources([Stock(Sp001, 5)]));

        AppliedInOrder(result, a);
        Rejected(result, b, PromotionReason.OutOfStock);
        Assert.Equal(3m, GiftQuantity(result));
    }

    [Fact]
    public void T2_161_BudgetShortageTakesPrecedenceOverStockShortage()
    {
        var offer = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 6)]);
        var budget = Budget(BudgetUnit.Quantity, 5);
        Fund(budget.Budget.Id, offer);
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp001, 0)], budget));

        BudgetBelow(result, offer, 5, 6);
    }

    [Fact]
    public void T2_162_GiftRetainsWarehouseAndLocation()
    {
        var offer = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 1)]);
        var location = Guid.NewGuid();
        offer.FreeItems[0].WarehouseId = Warehouse;
        offer.FreeItems[0].WarehouseLocationId = location;
        var result = Engine.Calculate(Order(), [offer], Resources([Stock(Sp001, 2)]));

        var gift = Assert.Single(OnlyAward(result, offer).Gifts);
        Assert.Equal(1m, gift.Quantity);
        Assert.Equal(Warehouse, gift.WarehouseId);
        Assert.Equal(location, gift.WarehouseLocationId);
    }
}
