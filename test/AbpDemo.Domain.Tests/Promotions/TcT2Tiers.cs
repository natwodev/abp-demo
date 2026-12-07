using System.Linq;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class TcT2Engine
{
    [Fact]
    public void T2_001_AmountOneBelowThreshold()
    {
        var offer = Offer(PromoBy.P, tiers: [new(100_000, 5)]);
        var result = Calculate(Order(Line(1, 1, 99_999)), offer);

        var trace = Below(result, offer, PromotionReason.AmountBelowBreakpoint, 99_999, 100_000);
        Assert.Equal(1m, trace.Required - trace.Actual);
        Assert.Equal(0m, result.DiscountTotal);
    }

    [Theory]
    [InlineData("T2-002", 100_000, 500_000, 9_500_000)]
    [InlineData("T2-003", 100_001, 500_005, 9_500_095)]
    public void PercentAtAndAboveThreshold(string tc, int amount, int discountCents, int netCents)
    {
        var offer = Offer(PromoBy.P, tiers: [new(100_000, 5)], code: tc);
        var result = Calculate(Order(Line(1, 1, amount)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal((offer.Breaks[0].Id, 1m, discountCents / 100m), (award.BreakId, award.Times, award.Discount));
        Assert.Equal(discountCents / 100m, result.DiscountTotal);
        Assert.Equal(netCents / 100m, result.NetTotal);
    }

    [Fact]
    public void T2_004_PercentUsesHighestQualifiedTier()
    {
        var offer = Offer(PromoBy.P, tiers: [new(100_000, 5), new(300_000, 10), new(500_000, 15)]);
        var result = Calculate(Order(Line(1, 1, 300_000)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal((offer.Breaks[1].Id, 1m, 30_000m), (award.BreakId, award.Times, award.Discount));
        Assert.Equal(270_000m, result.NetTotal);
    }

    [Theory]
    [InlineData("T2-005", 100)]
    [InlineData("T2-006", 101)]
    public void PercentCannotExceedOneHundred(string tc, int percent)
    {
        var offer = Offer(PromoBy.P, tiers: [new(100_000, percent)], code: tc);
        var result = Calculate(Order(Line(1, 1, 250_000)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(100m, Assert.IsType<PromotionAwardTrace>(award.Trace).Percent);
        Assert.Equal(250_000m, award.Discount);
        Assert.Equal(0m, result.NetTotal);
    }

    [Fact]
    public void T2_007_FixedDiscountIsAwardedOnceAtHighestTier()
    {
        var offer = Offer(tiers: [new(100_000, 10_000), new(200_000, 25_000)]);
        var result = Calculate(Order(Line(1, 1, 500_000)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal((offer.Breaks[1].Id, 1m, 25_000m), (award.BreakId, award.Times, award.Discount));
        Assert.Equal(475_000m, result.NetTotal);
    }

    [Fact]
    public void T2_008_PercentDiscountUsesMoneyCap()
    {
        var offer = Offer(PromoBy.P, tiers: [new(100_000, 20, Cap: 300_000)]);
        var result = Calculate(Order(Line(1, 1, 2_400_000)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(480_000m, Assert.IsType<PromotionAwardTrace>(award.Trace).UncappedDiscount);
        Assert.Equal(300_000m, award.Discount);
        Assert.Equal(2_100_000m, result.NetTotal);
    }

    [Theory]
    [InlineData("T2-009", PromoBy.A, 30_000, 20_000)]
    [InlineData("T2-010", PromoBy.P, 10, 20_000)]
    [InlineData("T2-011", PromoBy.P, 10, 0)]
    public void DiscountCapBoundaries(string tc, PromoBy promo, int discount, int cap)
    {
        var offer = Offer(promo, tiers: [new(100_000, discount, Cap: cap)], code: tc);
        var award = OnlyAward(Calculate(Order(Line(1, 1, 200_000)), offer), offer);

        Assert.Equal((1m, 20_000m), (award.Times, award.Discount));
    }

    [Theory]
    [InlineData("T2-012", 10_005, 10_005, 1_001, 9_004)]
    [InlineData("T2-013", 10_004, 10_004, 1_000, 9_004)]
    [InlineData("T2-014", 10_006, 10_006, 1_001, 9_005)]
    public void PercentDiscountRoundsAtHalfCent(string tc, int amountCents, int rawDiscountThousandths,
        int discountCents, int netCents)
    {
        var offer = Offer(PromoBy.P, tiers: [new(100, 10)], code: tc);
        var result = Calculate(Order(Line(1, 1, amountCents / 100m)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal(rawDiscountThousandths / 1000m, Assert.IsType<PromotionAwardTrace>(award.Trace).UncappedDiscount);
        Assert.Equal(discountCents / 100m, award.Discount);
        Assert.Equal(netCents / 100m, result.NetTotal);
    }

    [Fact]
    public void T2_015_RoundsEachLineBeforeSumming()
    {
        var result = Calculate(Order(Line(1, 0.5m, 2.01m), Line(2, 0.5m, 2.01m)));

        Assert.Equal(2.02m, result.SubTotal);
        Assert.Equal(2.02m, result.NetTotal);
    }

    [Fact]
    public void T2_016_QuantityChoosesPercentTierButMoneyIsDiscountBasis()
    {
        var offer = Offer(PromoBy.P, BreakBy.Q, PromotionType.L, [new(10, 4)], ProductRule("THUNG"));
        var award = OnlyAward(Calculate(Order(Line(1, 240, 10_000)), offer), offer);

        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        Assert.Equal((10m, 2_400_000m, 96_000m), (trace.BasisValue, trace.BasisAmount, award.Discount));
        var line = Assert.Single(trace.Lines);
        Assert.Equal((Bottle, (System.Guid?)Carton, 240m, (decimal?)10m),
            (line.FromUomId, line.CountingUomId, line.Quantity, line.CountingQuantity));
    }

    [Fact]
    public void T2_017_DocumentDiscountKeepsRoundedLineSum()
    {
        var offer = Offer(tiers: [new(1, 1)]);
        var result = Calculate(Order(Line(1, 1, 10), Line(2, 1, 10), Line(3, 1, 10)), offer);

        Assert.Equal(new[] { 0.33m, 0.33m, 0.34m }, result.LineDiscounts.Values.OrderBy(discount => discount));
        Assert.Equal(1m, result.LineDiscounts.Values.Sum());
        Assert.Equal(29m, result.NetTotal);
    }

    [Fact]
    public void T2_018_QuantityOneBelowThreshold()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3)]);
        var result = Calculate(Order(Line(1, 9, 10_000)), offer);

        var trace = Below(result, offer, PromotionReason.QuantityBelowBreakpoint, 9, 10);
        Assert.Equal(1m, trace.Required - trace.Actual);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Theory]
    [InlineData("T2-019", 10, 0, 1, 3, 0)]
    [InlineData("T2-020", 11, 0, 1, 3, 1)]
    [InlineData("T2-023", 30, 0, 3, 9, 0)]
    [InlineData("T2-024", 20, 2, 2, 6, 0)]
    public void GiftMultiplicity(string tc, int quantity, int maxCount, int times, int giftQuantity, int remaining)
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3, MaxCount: maxCount)], code: tc);
        var award = OnlyAward(Calculate(Order(Line(1, quantity, 10_000)), offer), offer);

        var gift = Assert.Single(award.Gifts);
        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        Assert.Equal((decimal)times, award.Times);
        Assert.Equal((Bottle, (decimal)giftQuantity), (gift.UomId, gift.Quantity));
        Assert.Equal(remaining, trace.RemainingBeforeTier - award.Times * trace.BreakValue);
    }

    [Theory]
    [InlineData("T2-021", 19, 0, 1, 9, 4)]
    [InlineData("T2-022", 29, 1, 2, 19, 5)]
    public void DescendingGiftTiersCarryUnusedQuantity(string tc, int quantity, int maxCount, int lowTimes,
        int remainingAtLowTier, int gifts)
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(9, Gift: 1), new(10, Gift: 3, MaxCount: maxCount)], code: tc);
        var result = Calculate(Order(Line(1, quantity, 10_000)), offer);

        Assert.Collection(Assert.Single(result.Applied).Awards,
            high => Assert.Equal((offer.Breaks[1].Id, 1m, 3m),
                (high.BreakId, high.Times, Assert.Single(high.Gifts).Quantity)),
            low =>
            {
                Assert.Equal((offer.Breaks[0].Id, (decimal)lowTimes, (decimal)lowTimes),
                    (low.BreakId, low.Times, Assert.Single(low.Gifts).Quantity));
                Assert.Equal(remainingAtLowTier, Assert.IsType<PromotionAwardTrace>(low.Trace).RemainingBeforeTier);
            });
        Assert.Equal(gifts, GiftQuantity(result));
    }

    [Fact]
    public void T2_025_MixedAwardUsesOnlyHighestDiscountAndStacksGifts()
    {
        var offer = Offer(PromoBy.AQ, BreakBy.Q, tiers: [new(9, 5_000, 1), new(10, 15_000, 3)]);
        var result = Calculate(Order(Line(1, 19, 10_000)), offer);

        Assert.Collection(Assert.Single(result.Applied).Awards,
            high => Assert.Equal((offer.Breaks[1].Id, 15_000m, 3m),
                (high.BreakId, high.Discount, Assert.Single(high.Gifts).Quantity)),
            low => Assert.Equal((offer.Breaks[0].Id, 0m, 1m),
                (low.BreakId, low.Discount, Assert.Single(low.Gifts).Quantity)));
        Assert.Equal(15_000m, result.DiscountTotal);
        Assert.Equal(4m, GiftQuantity(result));
        Assert.Equal(175_000m, result.NetTotal);
    }

    [Fact]
    public void T2_026_MultipliesEachGiftInATier()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 2)]);
        offer = offer with { FreeItems = [.. offer.FreeItems, Gift(offer.Breaks[0], Sp016, 3)] };
        var award = OnlyAward(Calculate(Order(Line(1, 20, 10_000)), offer), offer);

        Assert.Equal(2m, award.Times);
        Assert.Equal(2, award.Gifts.Count);
        var bottles = Assert.Single(award.Gifts, gift => gift.ProductId == Sp001.Id);
        var packets = Assert.Single(award.Gifts, gift => gift.ProductId == Sp016.Id);
        Assert.Equal((Bottle, 4m), (bottles.UomId, bottles.Quantity));
        Assert.Equal((Packet, 6m), (packets.UomId, packets.Quantity));
    }

    [Fact]
    public void T2_027_MoneyThresholdAlsoAllowsMultipleGifts()
    {
        var offer = Offer(PromoBy.Q, tiers: [new(100_000, Gift: 2, GiftProduct: Sp016)]);
        var award = OnlyAward(Calculate(Order(Line(1, 1, 250_000)), offer), offer);

        var gift = Assert.Single(award.Gifts);
        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        Assert.Equal(2m, award.Times);
        Assert.Equal((Packet, 4m), (gift.UomId, gift.Quantity));
        Assert.Equal(50_000m, trace.RemainingBeforeTier - award.Times * trace.BreakValue);
    }

    [Fact]
    public void T2_028_MultipleGiftsDoNotMultiplyFixedDiscount()
    {
        var offer = Offer(PromoBy.AQ, BreakBy.Q, tiers: [new(10, 12_000, 2)]);
        var result = Calculate(Order(Line(1, 30, 10_000)), offer);

        var award = OnlyAward(result, offer);
        Assert.Equal((3m, 12_000m, 6m), (award.Times, award.Discount, Assert.Single(award.Gifts).Quantity));
        Assert.Equal(288_000m, result.NetTotal);
    }

    [Theory]
    [InlineData("T2-029", 0, 3, 0)]
    [InlineData("T2-030", 10, 3, -1)]
    [InlineData("T2-032", -1, 1, 0)]
    public void InvalidLegacyQuantityTierIsRejected(string tc, int threshold, int gift, int maxCount)
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(threshold, Gift: gift, MaxCount: maxCount)], code: tc);
        var result = Calculate(Order(Line(1, 10, 10_000)), offer);

        Rejected(result, offer, PromotionReason.ConfigurationError);
        Assert.Equal(0m, GiftQuantity(result));
    }

    [Fact]
    public void T2_031_LegacyProgramWithoutTiersIsRejected()
    {
        var offer = Offer(tiers: []);
        var result = Calculate(Order(), offer);

        Rejected(result, offer, PromotionReason.ConfigurationError);
        Assert.Empty(result.Applied);
    }

    [Fact]
    public void T2_033_DuplicateLegacyTierDoesNotAwardGiftsTwice()
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, tiers: [new(10, Gift: 3), new(10, Gift: 3)]);
        var result = Calculate(Order(Line(1, 10, 10_000)), offer);

        var award = OnlyAward(result, offer);
        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        var gift = Assert.Single(award.Gifts);
        Assert.Equal(1m, award.Times);
        Assert.Equal((Sp001.Id, 3m), (gift.ProductId, gift.Quantity));
        Assert.Equal(0m, trace.RemainingBeforeTier - award.Times * trace.BreakValue);
    }
}
