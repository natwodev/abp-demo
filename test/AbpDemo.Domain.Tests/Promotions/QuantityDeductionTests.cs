using System;
using System.Collections.Generic;
using System.Linq;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

// Ô «Khấu trừ số tiền/số lượng đã chiết khấu» với mức tặng quà chia theo số lượng: số lượng đã đổi lấy quà
// (số lần tặng × mức) không được chương trình xét sau đếm lại.
public partial class TcT2Engine
{
    private static EngineLine Cartons(int idx, decimal quantity, EngineProduct? product = null) =>
        Line(idx, quantity, 240_000, product ?? Sp001, Carton);

    // Cứ 10 thùng tặng 1 gói, xét trước (ưu tiên 1).
    private static EngineOffer TenCartonGift(bool deduct = true, PromotionType type = PromotionType.G, RuleNode? rule = null)
    {
        var offer = Offer(PromoBy.Q, BreakBy.Q, type, [new(10, Gift: 1, GiftProduct: Sp016)], rule ?? ProductRule("THUNG"));
        offer.Program.PromoPriorityOrder = 1;
        offer.Program.DeductDiscountedAmountOfQuantity = deduct;
        return offer;
    }

    // Chương trình xét sau: đủ mức thì giảm tiền, để đọc số thùng đã đếm từ diễn giải của mức.
    private static EngineOffer LaterCartonDiscount(decimal threshold = 5, string code = "B", PromotionType type = PromotionType.G,
        RuleNode? rule = null)
    {
        var offer = Offer(PromoBy.A, BreakBy.Q, type, [new(threshold, 10_000)], rule ?? ProductRule("THUNG"), code);
        offer.Program.PromoPriorityOrder = 2;
        return offer;
    }

    private static PromotionAwardTrace Trace(EngineResult result, EngineOffer offer) =>
        Assert.IsType<PromotionAwardTrace>(OnlyAward(result, offer).Trace);

    [Fact]
    public void Quantity_used_for_gifts_is_not_counted_again_by_later_programs()
    {
        var gift = TenCartonGift();
        var later = LaterCartonDiscount();

        var result = Calculate(Order(Cartons(1, 25)), later, gift);

        Assert.Equal(2m, OnlyAward(result, gift).Times);
        var trace = Trace(result, later);
        Assert.Equal(5m, trace.BasisValue);
        var line = Assert.Single(trace.Lines);
        Assert.Equal((5m, 20m), (line.CountingQuantity, line.UsedQuantity));
        // Không trừ tiền của số lượng đã dùng: mức chia theo số lượng vẫn tính trên toàn bộ thành tiền.
        Assert.Equal(6_000_000m, trace.BasisAmount);

        var plain = Calculate(Order(Cartons(1, 25)), LaterCartonDiscount(), TenCartonGift(deduct: false));
        Assert.Equal(25m, Assert.IsType<PromotionAwardTrace>(Assert.Single(Assert.Single(plain.Applied,
            x => x.Code == "B").Awards).Trace).BasisValue);
    }

    [Fact]
    public void Used_quantity_converts_between_counting_units()
    {
        // 600 chai = 25 thùng; chương trình trước dùng 20 thùng = 480 chai, chương trình sau đếm theo chai.
        var gift = TenCartonGift();
        var later = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G, [new(100, Gift: 1, GiftProduct: Sp016)], ProductRule(), "B");
        later.Program.PromoPriorityOrder = 2;

        var result = Calculate(Order(Line(1, 600, 10_000)), later, gift);

        var award = OnlyAward(result, later);
        Assert.Equal(1m, award.Times);
        var line = Assert.Single(Assert.IsType<PromotionAwardTrace>(award.Trace).Lines);
        Assert.Equal((120m, 480m), (line.CountingQuantity, line.UsedQuantity));
    }

    [Fact]
    public void Group_deduction_takes_lines_in_order_and_never_goes_below_zero()
    {
        var group = Predicate("PRODUCT_GROUP", ["TET"], "THUNG");
        var gift = TenCartonGift(rule: group);
        // Chương trình xét theo dòng (L) luôn được xét trước chương trình nhóm nên không bị trừ; chương trình sau là nhóm.
        var later = LaterCartonDiscount(rule: group);

        var result = Calculate(Order(Cartons(1, 8), Cartons(2, 17, Sp002)), later, gift);

        // 25 thùng → 2 lần tặng → trừ 20: dòng 1 hết 8 (còn 0, không âm), dòng 2 trừ 12 còn 5.
        var trace = Trace(result, later);
        Assert.Equal(5m, trace.BasisValue);
        Assert.Equal([(1, 0m, 8m), (2, 5m, 12m)],
            trace.Lines.Select(x => (x.LineIdx, x.CountingQuantity.GetValueOrDefault(), x.UsedQuantity.GetValueOrDefault())));
    }

    [Fact]
    public void Several_tiers_deduct_each_tier_times_its_threshold()
    {
        var gift = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G,
            [new(10, Gift: 2, GiftProduct: Sp016), new(3, Gift: 1, GiftProduct: Sp016)], ProductRule("THUNG"));
        gift.Program.PromoPriorityOrder = 1;
        gift.Program.DeductDiscountedAmountOfQuantity = true;
        var later = LaterCartonDiscount(1);

        // 27 thùng: mức 10 × 2 lần = 20, mức 3 × 2 lần = 6 → trừ 26, còn 1.
        var result = Calculate(Order(Cartons(1, 27)), later, gift);

        Assert.Equal(1m, Trace(result, later).BasisValue);
    }

    [Fact]
    public void Pending_or_declined_gifts_do_not_deduct_until_the_gift_is_received()
    {
        var gift = TenCartonGift();
        gift.Program.PopupToSelectFreeItem = true;
        var alternative = Gift(gift.Breaks[0], Sp009, 1);
        gift = gift with { FreeItems = [.. gift.FreeItems, alternative] };
        var later = LaterCartonDiscount();
        var choices = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>();
        var order = Order(Cartons(1, 25)) with { GiftSelections = choices };

        var pending = Calculate(order, later, gift);
        Rejected(pending, gift, PromotionReason.GiftSelectionPending);
        Assert.Equal(25m, Trace(pending, later).BasisValue);

        choices[Assert.Single(pending.GiftGroups).Key] = [alternative.Id];
        var chosen = Calculate(order, later, gift);
        Assert.Equal(Sp009.Id, Assert.Single(OnlyAward(chosen, gift).Gifts).ProductId);
        Assert.Equal(5m, Trace(chosen, later).BasisValue);

        // Khách tự chọn (không tự thêm quà) và không nhận món nào.
        var optional = TenCartonGift();
        var declined = Calculate(Order(Cartons(1, 25)) with
        {
            GiftSelections = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>
            {
                [new(optional.Breaks[0].Id, null)] = []
            }
        }, LaterCartonDiscount(), optional);
        Rejected(declined, optional, PromotionReason.GiftDeclined);
        Assert.Equal(25m, Assert.IsType<PromotionAwardTrace>(Assert.Single(Assert.Single(declined.Applied).Awards).Trace)
            .BasisValue);
    }

    [Fact]
    public void Out_of_stock_or_out_of_budget_gifts_do_not_deduct()
    {
        var gift = TenCartonGift();
        var later = LaterCartonDiscount();
        var noGiftStock = Products.Select(product => Stock(product, product == Sp016 ? 0 : 10_000)).ToArray();

        var outOfStock = Engine.Calculate(Order(Cartons(1, 25)), [later, gift], Resources(noGiftStock));
        Rejected(outOfStock, gift, PromotionReason.OutOfStock);
        Assert.Equal(25m, Trace(outOfStock, later).BasisValue);

        var budget = new PromotionBudget(Guid.NewGuid())
        {
            Code = "NS", Description = "NS", Status = BudgetStatus.Completed, FromDate = ProgramStart, ToDate = ProgramEnd,
            ApplyFor = BudgetUnit.Quantity, TotalBudget = 1, RemainingBudget = 1
        };
        gift.Breaks[0].PromotionBudgetId = budget.Id;
        var outOfBudget = Engine.Calculate(Order(Cartons(1, 25)), [later, gift], Resources(null, new EngineBudget(budget, [])));
        Rejected(outOfBudget, gift, PromotionReason.BudgetExhausted);
        Assert.Equal(25m, Trace(outOfBudget, later).BasisValue);
    }

    [Fact]
    public void Amount_gift_tiers_and_discount_only_programs_keep_the_quantity()
    {
        // Mức tặng quà chia theo số tiền: giữ nguyên như cũ, không trừ số lượng.
        var amountGift = Offer(PromoBy.Q, BreakBy.A, PromotionType.G, [new(1_000_000, Gift: 1, GiftProduct: Sp016)],
            ProductRule("THUNG"));
        amountGift.Program.PromoPriorityOrder = 1;
        amountGift.Program.DeductDiscountedAmountOfQuantity = true;
        var later = LaterCartonDiscount();
        var result = Calculate(Order(Cartons(1, 25)), later, amountGift);
        Assert.Equal(6m, OnlyAward(result, amountGift).Times);
        Assert.Equal((25m, 6_000_000m), (Trace(result, later).BasisValue, Trace(result, later).BasisAmount));

        // Chia theo số lượng nhưng chỉ giảm tiền (không tặng quà): chỉ trừ tiền như cũ.
        var discountOnly = Offer(PromoBy.A, BreakBy.Q, PromotionType.G, [new(10, 100_000)], ProductRule("THUNG"));
        discountOnly.Program.PromoPriorityOrder = 1;
        discountOnly.Program.DeductDiscountedAmountOfQuantity = true;
        var afterDiscount = Calculate(Order(Cartons(1, 25)), LaterCartonDiscount(), discountOnly);
        var trace = Assert.IsType<PromotionAwardTrace>(Assert.Single(Assert.Single(afterDiscount.Applied,
            x => x.Code == "B").Awards).Trace);
        Assert.Equal((25m, 5_900_000m), (trace.BasisValue, trace.BasisAmount));
    }

    [Fact]
    public void Discount_and_gift_tier_deducts_its_money_once_and_its_gift_quantity()
    {
        var mixed = Offer(PromoBy.AQ, BreakBy.Q, PromotionType.G, [new(10, 100_000, 1, GiftProduct: Sp016)], ProductRule("THUNG"));
        mixed.Program.PromoPriorityOrder = 1;
        mixed.Program.DeductDiscountedAmountOfQuantity = true;
        var percent = Offer(PromoBy.P, BreakBy.Q, PromotionType.G, [new(5, 10)], ProductRule("THUNG"), "B");
        percent.Program.PromoPriorityOrder = 2;

        var result = Calculate(Order(Cartons(1, 25)), percent, mixed);

        var award = OnlyAward(result, percent);
        var trace = Assert.IsType<PromotionAwardTrace>(award.Trace);
        // Tiền chỉ trừ khoản giảm 100.000 ₫, không trừ giá trị 20 thùng đã đổi quà; số lượng còn 5 thùng.
        Assert.Equal((5m, 5_900_000m, 590_000m), (trace.BasisValue, trace.BasisAmount, award.Discount));
    }

    [Fact]
    public void Rejected_later_program_reports_the_quantity_already_used()
    {
        var gift = TenCartonGift();
        var later = LaterCartonDiscount(10);

        var result = Calculate(Order(Cartons(1, 25)), later, gift);

        var trace = Below(result, later, PromotionReason.QuantityBelowBreakpoint, 5, 10);
        Assert.Equal(20m, trace.UsedQuantity);
        var alone = LaterCartonDiscount(10);
        Assert.Null(Below(Calculate(Order(Cartons(1, 5)), alone), alone, PromotionReason.QuantityBelowBreakpoint, 5, 10)
            .UsedQuantity);
    }

    [Fact]
    public void Best_deal_is_ranked_on_the_quantity_left_by_earlier_programs()
    {
        var gift = TenCartonGift();
        // Trên đủ 25 thùng chương trình B lợi hơn (50.000 ₫); trên 5 thùng còn lại, C lợi hơn (30.000 ₫ so với 20.000 ₫).
        var b = Offer(PromoBy.A, BreakBy.Q, PromotionType.G, [new(5, 20_000), new(10, 50_000)], ProductRule("THUNG"), "B");
        var c = Offer(PromoBy.A, BreakBy.Q, PromotionType.G, [new(5, 30_000)], ProductRule("THUNG"), "C");
        b.Program.SelectionMode = c.Program.SelectionMode = SelectionMode.BestDeal;
        b.Program.PromoPriorityOrder = 2;
        c.Program.PromoPriorityOrder = 3;

        var result = Calculate(Order(Cartons(1, 25)), b, c, gift);

        AppliedInOrder(result, gift, c);
        Assert.Equal(30_000m, OnlyAward(result, c).Discount);
        Rejected(result, b, PromotionReason.NotBestDeal);
    }

    [Fact]
    public void Upgrade_suggestion_uses_the_quantity_left_after_gifts()
    {
        var gift = TenCartonGift();
        gift.Breaks[0].MaxCount = 2;
        var later = LaterCartonDiscount(10);
        later.Program.AllowInSuggestions = true;

        var suggestion = Assert.Single(Engine.Suggest(Order(Cartons(1, 25)), [later, gift], Resources(),
            new HashSet<Guid> { Sp001.Id }));

        // Đã dùng tối đa 20 thùng cho quà, còn 5: mua thêm 5 thùng là đủ mức 10 thùng của chương trình sau.
        Assert.Equal(later.Program.Id, suggestion.ProgramId);
        Assert.Equal((5m, Carton, (int?)1), (suggestion.Quantity, suggestion.UomId, suggestion.LineIdx));
        Assert.Equal(10m, suggestion.Award.Trace!.BasisValue);
    }
}
