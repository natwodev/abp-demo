using System;
using System.Collections.Generic;
using System.Linq;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class PromotionEngineTests
{
    [Theory]
    [InlineData(ThresholdType.Percent, 70, true)]
    [InlineData(ThresholdType.Percent, 71, false)]
    [InlineData(ThresholdType.Quantity, 3, true)]
    [InlineData(ThresholdType.Quantity, 2, false)]
    [InlineData(ThresholdType.Never, null, false)]
    [InlineData(null, null, true)]
    public void An_upgrade_suggestion_checks_the_tier_threshold_and_adds_the_missing_quantity(
        ThresholdType? threshold, int? value, bool expected)
    {
        var promo = Offer(PromoBy.P, BreakBy.Q, PromotionType.G, Pred("PRODUCT", Product.Code, "THUNG"),
            [(5, 5, 0, 0), (10, 10, 0, 0)]);
        promo.Program.AllowInSuggestions = true;
        promo.Program.SuggestionThresholdType = ThresholdType.Never;
        if (threshold is null)
            promo.Program.SuggestionThresholdType = null;
        promo.Breaks[1].SuggestedThresholdType = threshold;
        promo.Breaks[1].SuggestedThresholdValue = value;
        var order = Order(7) with { Lines = [new(1, Product, CaseId, 7, 240)] };
        var suggestions = Engine.Suggest(order, [promo], Resources(), new HashSet<Guid> { Product.Id });
        if (!expected)
        {
            Assert.Empty(suggestions);
            return;
        }
        var suggestion = Assert.Single(suggestions);
        Assert.Equal(3, suggestion.Quantity);
        Assert.Equal(CaseId, suggestion.UomId);
        Assert.Equal(1, suggestion.LineIdx);
        var amended = order with { Lines = [order.Lines[0] with { Quantity = 7 + suggestion.Quantity }] };
        var perk = Assert.Single(Assert.Single(Calculate(amended, [promo]).Applied).Awards);
        Assert.Equal(promo.Breaks[1].Id, perk.BreakId);
        Assert.Equal(10, perk.Trace!.Percent);
    }

    [Fact]
    public void Spend_suggestions_respect_the_program_threshold_and_skip_unavailable_or_disabled_offers()
    {
        var order = Order(7);
        var promo = Offer(PromoBy.Q, BreakBy.A, PromotionType.G, tiers: [(100, 0, 2, 0)]);
        promo.Program.AllowInSuggestions = true;
        promo.Program.SuggestionThresholdType = ThresholdType.Amount;
        promo.Program.SuggestionThresholdValue = 29;
        var active = new HashSet<Guid> { Product.Id, Other.Id };
        Assert.Empty(Engine.Suggest(order, [promo], Resources(), active));
        promo.Program.SuggestionThresholdValue = 30;
        Assert.Empty(Engine.Suggest(order, [promo], Resources(stock: 1), active));
        Assert.Equal(3, Assert.Single(Engine.Suggest(order, [promo], Resources(), active)).Quantity);
        promo.Breaks[0].PromotionBudgetId = Guid.NewGuid();
        Assert.Empty(Engine.Suggest(order with { GiftSelections = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>() },
            [promo], Resources(), active));
        promo.Breaks[0].PromotionBudgetId = null;
        promo.Program.AllowInSuggestions = false;
        Assert.Empty(Engine.Suggest(order, [promo], Resources(), active));
    }

    [Fact]
    public void Gift_alternatives_reserve_only_the_selected_option_and_apply_the_earned_multiplier()
    {
        var promo = Offer(PromoBy.Q, BreakBy.Q, tiers: [(5, 0, 2, 0)]);
        promo.Program.PopupToSelectFreeItem = true;
        var second = new PromotionFreeItem(Guid.NewGuid())
        {
            PromotionBreakId = promo.Breaks[0].Id, ProductId = Other.Id, UomId = UnitId, Quantity = 3, Idx = 2
        };
        promo = promo with { FreeItems = [.. promo.FreeItems, second] };
        var budget = new PromotionBudget(Guid.NewGuid())
        {
            Status = BudgetStatus.Completed, FromDate = Today, ToDate = Today,
            ApplyFor = BudgetUnit.Quantity, TotalBudget = 6, RemainingBudget = 6
        };
        promo.Breaks[0].PromotionBudgetId = budget.Id;
        var resources = Resources(stock: 3) with
        {
            Stock = [.. Resources(stock: 3).Stock, new(Guid.NewGuid(), Other.Id, WarehouseId, CompanyId, 15)],
            Budgets = new Dictionary<Guid, EngineBudget> { [budget.Id] = new(budget, []) }
        };
        var choices = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>();
        var order = Order(10) with { GiftSelections = choices };
        var pending = Engine.Calculate(order, [promo], resources);
        var group = Assert.Single(pending.GiftGroups);
        Assert.True(group.ChooseOne);
        Assert.True(group.Pending);
        Assert.False(group.Options[0].CanSelect);
        Assert.True(group.Options[1].CanSelect);
        Assert.Empty(pending.Applied);

        choices[group.Key] = [promo.FreeItems[0].Id, second.Id];
        Assert.True(Assert.Single(Engine.Calculate(order, [promo], resources).GiftGroups).Pending);
        choices[group.Key] = [second.Id];
        var result = Engine.Calculate(order, [promo], resources);
        Assert.False(Assert.Single(result.GiftGroups).Pending);
        var award = Assert.Single(Assert.Single(result.Applied).Awards);
        var gift = Assert.Single(award.Gifts);
        Assert.Equal(Other.Id, gift.ProductId);
        Assert.Equal(6, gift.Quantity);
        Assert.Equal(6, award.Charge!.Cost);

        budget.TotalBudget = budget.RemainingBudget = 5;
        var blocked = Engine.Calculate(order, [promo], resources);
        var rejection = Assert.Single(blocked.Rejected);
        Assert.Equal(PromotionReason.BudgetExhausted, rejection.Reason);
        Assert.Equal(new PromotionBudgetRejection(budget.Id, budget.Code, budget.Description, BudgetUnit.Quantity,
            BudgetRejectionCause.Insufficient, 5, 6), rejection.Trace!.Budget);
        var warning = Assert.Single(blocked.Warnings);
        Assert.Equal(PromotionReason.BudgetExhausted, warning.Reason);
        Assert.Equal(rejection.Trace, warning.Trace);

        promo.Program.PopupToSelectFreeItem = false;
        promo.Program.AutoAddFreeItem = true;
        var automatic = Assert.Single(Engine.Calculate(order, [promo], resources).Rejected);
        Assert.Equal(PromotionReason.BudgetExhausted, automatic.Reason);
        Assert.Equal(rejection.Trace, automatic.Trace);
    }

    [Fact]
    public void An_optional_gift_can_be_declined_without_losing_the_cash_discount()
    {
        var promo = Offer(PromoBy.AQ, BreakBy.Q, tiers: [(5, 10, 2, 0)]);
        var choices = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>();
        var order = Order(10) with { GiftSelections = choices };
        var pending = Calculate(order, [promo]);
        var group = Assert.Single(pending.GiftGroups);
        Assert.True(group.Pending);
        Assert.Equal(10, pending.DiscountTotal);
        Assert.Empty(Assert.Single(Assert.Single(pending.Applied).Awards).Gifts);
        choices[group.Key] = [];
        var declined = Calculate(order, [promo]);
        Assert.False(Assert.Single(declined.GiftGroups).Pending);
        Assert.Empty(Assert.Single(Assert.Single(declined.Applied).Awards).Gifts);
        choices[group.Key] = [Assert.Single(promo.FreeItems).Id];
        Assert.Equal(4, Assert.Single(Assert.Single(Assert.Single(Calculate(order, [promo]).Applied).Awards).Gifts).Quantity);
        Assert.Empty(Calculate(Order(10), [promo]).GiftGroups);
    }
}
