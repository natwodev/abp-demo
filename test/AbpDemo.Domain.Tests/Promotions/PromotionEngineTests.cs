using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using AbpDemo.Promotions;
using Xunit;

namespace AbpDemo;

public partial class PromotionEngineTests
{
    private static readonly DateOnly Today = new(2026, 12, 7);
    private static readonly Guid CompanyId = Guid.NewGuid();
    private static readonly Guid UnitId = Guid.NewGuid();
    private static readonly Guid CaseId = Guid.NewGuid();
    private static readonly Guid WarehouseId = Guid.NewGuid();
    private static readonly EngineProduct Product = new(Guid.NewGuid(), "SP001", 10, UnitId,
        [new(UnitId, "CHAI", 1), new(CaseId, "THUNG", 24)],
        new Dictionary<string, IReadOnlyList<DimensionValue>>
        {
            ["PRODUCT_CLASS"] = [new(Guid.NewGuid(), "NGK"), new(Guid.NewGuid(), "DU")]
        });
    private static readonly EngineProduct Other = new(Guid.NewGuid(), "SP002", 10, UnitId,
        [new(UnitId, "CHAI", 1)], new Dictionary<string, IReadOnlyList<DimensionValue>>());
    private static readonly PromotionRuleValidator Validator = new();
    private static readonly PromotionEngine Engine = new(Validator, new());

    [Fact]
    public void Quantity_tiers_stack_from_largest_to_smallest_and_give_four_on_nineteen()
    {
        var promotion = Offer(PromoBy.Q, BreakBy.Q, tiers: [(9, 0, 1, 0), (10, 0, 3, 0)]);
        var applied = Assert.Single(Calculate(Order(19), [promotion]).Applied);
        Assert.Equal(4, applied.Awards.SelectMany(x => x.Gifts).Sum(x => x.Quantity));
        Assert.Equal(new[] { 10m, 9m }, applied.Awards.Select(x => promotion.Breaks.Single(b => b.Id == x.BreakId).BreakValue));

        var shortfall = Assert.Single(Calculate(Order(8), [promotion]).Rejected);
        Assert.Equal(PromotionReason.QuantityBelowBreakpoint, shortfall.Reason);
        Assert.Equal(UnitId, Assert.Single(shortfall.Trace!.CountingUnits!));
    }

    [Fact]
    public void Max_count_caps_each_quantity_tier_and_leaves_capacity_for_lower_tiers()
    {
        var promotion = Offer(PromoBy.Q, BreakBy.Q, tiers: [(5, 0, 1, 0), (10, 0, 3, 1)]);
        var award = Assert.Single(Calculate(Order(25), [promotion]).Applied).Awards;
        Assert.Equal(new[] { 1m, 3m }, award.Select(x => x.Times));
        Assert.Equal(6, award.SelectMany(x => x.Gifts).Sum(x => x.Quantity));
    }

    [Fact]
    public void Percent_uses_only_the_highest_tier_and_caps_the_rate_at_one_hundred()
    {
        var promotion = Offer(PromoBy.P, tiers: [(5, 10, 0, 0), (20, 135, 0, 0)]);
        var result = Calculate(Order(10), [promotion]);
        var award = Assert.Single(Assert.Single(result.Applied).Awards);
        Assert.Equal(promotion.Breaks[1].Id, award.BreakId);
        Assert.Equal(100, award.Discount);
        Assert.Equal(0, result.NetTotal);
    }

    [Theory]
    [InlineData(PromotionType.L, 22)]
    [InlineData(PromotionType.G, 22)]
    [InlineData(PromotionType.D, 42)]
    public void Quantity_tier_percentage_uses_eligible_amount_after_basis_deductions(PromotionType type, int discount)
    {
        var order = Order(12) with
        {
            Lines = [new(1, Product, UnitId, 12, 10), new(2, Other, UnitId, 10, 10)]
        };
        var prior = Offer(PromoBy.A, rule: Pred("PRODUCT", "SP001", "BASE"), tiers: [(1, 10, 0, 0)]);
        prior.Program.PromoPriorityOrder = 1;
        prior.Program.DeductDiscountedAmountOfQuantity = true;
        var rule = type == PromotionType.D ? null : Pred("PRODUCT", "SP001", "BASE");
        var percent = Offer(PromoBy.P, BreakBy.Q, type, rule, [(1, 10, 0, 0), (12, 20, 0, 0)]);

        var award = Assert.Single(Calculate(order, [percent, prior]).Applied.Single(x => x.ProgramId == percent.Program.Id).Awards);
        Assert.Equal(percent.Breaks[1].Id, award.BreakId);
        Assert.Equal(discount, award.Discount);
    }

    [Fact]
    public void Amount_uses_one_tier_and_never_multiplies_the_discount()
    {
        var promotion = Offer(PromoBy.A, tiers: [(10, 3, 0, 0), (20, 8, 0, 0)]);
        promotion.Breaks[1].UpperLimit = 7;
        var result = Calculate(Order(10), [promotion]);
        var award = Assert.Single(Assert.Single(result.Applied).Awards);
        Assert.Equal(7, award.Discount);
        Assert.Equal(1, award.Times);
    }

    [Fact]
    public void Amount_and_quantity_combines_one_discount_with_cumulative_gifts()
    {
        var promotion = Offer(PromoBy.AQ, BreakBy.Q, tiers: [(9, 2, 1, 0), (10, 4, 3, 0)]);
        var result = Calculate(Order(29), [promotion]);
        Assert.Equal(4, result.DiscountTotal);
        Assert.Equal(7, Assert.Single(result.Applied).Awards.SelectMany(x => x.Gifts).Sum(x => x.Quantity));
    }

    [Fact]
    public void Quantity_basis_converts_to_the_condition_unit_and_skips_products_without_it()
    {
        var order = Order(24) with
        {
            Lines = [new(1, Product, UnitId, 48, 10), new(2, Other, UnitId, 500, 10)]
        };
        var condition = new RuleNode("PREDICATE", Dimension: "PRODUCT", Operator: "IN", UomCode: "THUNG",
            Values: [new(Code: "SP001"), new(Code: "SP002")]);
        var promotion = Offer(PromoBy.Q, BreakBy.Q, PromotionType.G, condition, [(1, 0, 1, 0)]);
        Assert.Equal(2, Assert.Single(Assert.Single(Calculate(order, [promotion]).Applied).Awards).Times);
    }

    [Fact]
    public void Document_quantity_uses_the_first_product_unit_for_every_line()
    {
        var outsideGroup = Product with { Id = Guid.NewGuid(), Code = "SP003" };
        var member = Product with
        {
            Attributes = new Dictionary<string, IReadOnlyList<DimensionValue>>
            {
                ["PRODUCT_GROUP"] = [new(Guid.NewGuid(), "TET")]
            }
        };
        var order = Order(24) with
        {
            Lines = [new(1, member, UnitId, 24, 10), new(2, outsideGroup, UnitId, 48, 10), new(3, Other, UnitId, 500, 10)]
        };
        var promotion = Offer(PromoBy.P, BreakBy.Q, PromotionType.D, Pred("PRODUCT_GROUP", "TET", "THUNG"),
            [(3, 10, 0, 0), (4, 20, 0, 0)]);
        var award = Assert.Single(Assert.Single(Calculate(order, [promotion]).Applied).Awards);
        Assert.Equal(promotion.Breaks[0].Id, award.BreakId);
        Assert.Equal(572, award.Discount);
    }

    [Fact]
    public void Line_programs_run_before_group_and_document_even_when_priorities_disagree()
    {
        var document = Offer(PromoBy.A, type: PromotionType.D);
        document.Program.PromoPriorityOrder = 0;
        var group = Offer(PromoBy.A, type: PromotionType.G);
        var line = Offer(PromoBy.A, type: PromotionType.L);
        line.Program.PromoPriorityOrder = 1000;
        var result = Calculate(Order(10), [document, group, line]);
        Assert.Equal(new[] { line.Program.Id, group.Program.Id, document.Program.Id }, result.Applied.Select(x => x.ProgramId));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Exclusion_works_in_both_directions(bool fromWinner)
    {
        var first = Offer(PromoBy.A, type: PromotionType.L);
        var second = Offer(PromoBy.A, type: PromotionType.D);
        if (fromWinner)
            first = first with { Exclusions = new HashSet<Guid> { second.Program.Id } };
        else
            second = second with { Exclusions = new HashSet<Guid> { first.Program.Id } };

        var result = Calculate(Order(10), [second, first]);
        Assert.Equal(first.Program.Id, Assert.Single(result.Applied).ProgramId);
        Assert.Equal(PromotionReason.Excluded, Assert.Single(result.Rejected).Reason);
    }

    [Fact]
    public void Apply_only_this_promotion_precedes_and_blocks_only_the_same_type()
    {
        var only = Offer(PromoBy.A, type: PromotionType.L);
        only.Program.ApplyOnlyThisPromo = true;
        var line = Offer(PromoBy.A, type: PromotionType.L);
        line.Program.PromoPriorityOrder = 0;
        var document = Offer(PromoBy.A, type: PromotionType.D);
        var result = Calculate(Order(10), [line, document, only]);
        Assert.Equal(new[] { only.Program.Id, document.Program.Id }, result.Applied.Select(x => x.ProgramId));
        Assert.Equal(PromotionReason.ExclusivityConflict, Assert.Single(result.Rejected).Reason);
    }

    [Theory]
    [InlineData(true, PromotionReason.NotBestDeal)]
    [InlineData(false, PromotionReason.ExclusivityGroup)]
    public void Best_offer_considers_the_sales_value_of_gifts(bool bestDeal, PromotionReason reason)
    {
        var early = Offer(PromoBy.A, tiers: [(1, 9, 0, 0)]);
        var gift = Offer(PromoBy.Q, BreakBy.Q, tiers: [(10, 0, 1, 0)]);
        early.Program.PromoPriorityOrder = 1;
        if (bestDeal)
            early.Program.SelectionMode = gift.Program.SelectionMode = SelectionMode.BestDeal;
        else
            early.Program.ExclusivityGroupCode = gift.Program.ExclusivityGroupCode = "TET";

        var result = Calculate(Order(10), [early, gift]);
        Assert.Equal(gift.Program.Id, Assert.Single(result.Applied).ProgramId);
        Assert.Equal(reason, Assert.Single(result.Rejected).Reason);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Group_uses_next_offer_after_the_highest_ranked_fails_checkout(bool bestDeal)
    {
        var first = Offer(PromoBy.A, tiers: [(1, 60, 0, 0)]);
        var fallback = Offer(PromoBy.A, type: PromotionType.G, tiers: [(1, 30, 0, 0)]);
        var winner = Offer(PromoBy.A, type: PromotionType.D, tiers: [(1, 50, 0, 0)]);
        if (bestDeal)
            fallback.Program.SelectionMode = winner.Program.SelectionMode = SelectionMode.BestDeal;
        else
            fallback.Program.ExclusivityGroupCode = winner.Program.ExclusivityGroupCode = "TET";

        var result = Calculate(Order(10), [fallback, winner, first]);
        Assert.Equal(new[] { first.Program.Id, fallback.Program.Id }, result.Applied.Select(x => x.ProgramId));
        var rejection = Assert.Single(result.Rejected);
        Assert.Equal(winner.Program.Id, rejection.ProgramId);
        Assert.Equal(PromotionReason.DiscountExceedsAmount, rejection.Reason);
        Assert.Equal(10, result.NetTotal);
    }

    [Fact]
    public void Date_status_first_order_and_prior_use_gates_return_distinct_reasons()
    {
        var order = Order(10);
        var open = Offer(PromoBy.A, complete: false);
        Assert.Equal(PromotionReason.PromotionInactive, Reject(order, open));
        Assert.Single(Calculate(order with { IncludeOpen = true }, [open]).Applied);
        var cancelled = Offer(PromoBy.A);
        cancelled.Program.Cancel();
        Assert.Equal(PromotionReason.PromotionInactive, Reject(order with { IncludeOpen = true }, cancelled));

        var offer = Offer(PromoBy.A);
        offer.Program.FromDate = Today.AddDays(1);
        Assert.Equal(PromotionReason.NotYetActive, Reject(order, offer));
        offer.Program.FromDate = Today.AddDays(-2);
        offer.Program.PromoEndDate = true;
        offer.Program.ToDate = Today.AddDays(-1);
        Assert.Equal(PromotionReason.Expired, Reject(order, offer));
        offer.Program.ToDate = Today;
        offer.Program.FirstOrderByCustomer = true;
        Assert.Equal(PromotionReason.NotFirstOrder, Reject(order with { HasPriorOrder = true }, offer));
        offer.Program.FirstOrderByCustomer = false;
        offer.Program.FirstOrderByPromoProgram = true;
        Assert.Equal(PromotionReason.AlreadyUsed, Reject(order with { UsedPrograms = new HashSet<Guid> { offer.Program.Id } }, offer));
        Assert.Single(Calculate(order, [offer]).Applied);
    }

    [Fact]
    public void Nested_groups_use_the_current_product_line_and_match_hierarchy_and_weekday()
    {
        var root = new RuleNode("ANY",
        [
            new("ALL", [Pred("PRODUCT_CLASS", "DU", "BASE"), Pred("TERRITORY", "NAM"), Pred("DAY_OF_WEEK", "MON"),
                new("NOT", [Pred("PRODUCT", "SP002", "BASE")])]),
            Pred("TERRITORY", "BAC")
        ]);
        var order = Order(3) with
        {
            Lines = [new(1, Product, UnitId, 3, 10), new(2, Other, UnitId, 3, 10)]
        };
        var result = Calculate(order, [Offer(PromoBy.A, rule: root)]);
        Assert.Equal(5, result.LineDiscounts[1]);
        Assert.Equal(0, result.LineDiscounts[2]);
    }

    [Fact]
    public void Must_have_checks_all_products_and_sums_converted_quantities_across_lines()
    {
        var root = new RuleNode("MUST_HAVE", Values: [new(Code: "SP001", UomCode: "THUNG", Quantity: 1),
            new(Code: "SP002", UomCode: "BASE", Quantity: 1)]);
        var promotion = Offer(PromoBy.A, type: PromotionType.D, rule: root);
        var order = Order(24);
        Assert.Equal(PromotionReason.MustHaveMissing, Reject(order, promotion));
        order = order with { Lines = [new(1, Product, UnitId, 12, 10), new(2, Product, UnitId, 12, 10), new(3, Other, UnitId, 1, 10)] };
        Assert.Single(Calculate(order, [promotion]).Applied);
    }

    [Fact]
    public void Budget_gates_check_allocations_and_remaining_resources_between_programs()
    {
        var budget = new PromotionBudget(Guid.NewGuid())
        {
            FromDate = Today, ToDate = Today, ApplyFor = BudgetUnit.Amount, Status = BudgetStatus.Completed,
            TotalBudget = 11, RemainingBudget = 11
        };
        var allocation = new PromotionBudgetAllocation(Guid.NewGuid())
            { CompanyId = CompanyId, AllocatedAmount = 9 };
        var resources = Resources() with
        {
            Budgets = new Dictionary<Guid, EngineBudget> { [budget.Id] = new(budget, [allocation]) }
        };
        var first = Offer(PromoBy.A);
        var second = Offer(PromoBy.A);
        first.Breaks[0].PromotionBudgetId = second.Breaks[0].PromotionBudgetId = budget.Id;
        var result = Engine.Calculate(Order(10), [first, second], resources);
        Assert.Equal(5, Assert.Single(Assert.Single(result.Applied).Awards).Charge!.Cost);
        var rejection = Assert.Single(result.Rejected);
        Assert.Equal(PromotionReason.BudgetExhausted, rejection.Reason);
        Assert.Equal(BudgetRejectionCause.Insufficient, rejection.Trace!.Budget!.Cause);
        Assert.Equal(4, rejection.Trace.Budget.Available);
        Assert.Equal(11, budget.RemainingBudget);
        Assert.Equal(0, allocation.UsedAmount);
    }

    [Fact]
    public void Stock_shortage_rejects_gift_only_awards_and_preserves_the_AQ_cash_discount()
    {
        var qty = Offer(PromoBy.Q, BreakBy.Q, tiers: [(10, 0, 2, 0)]);
        var mixed = Offer(PromoBy.AQ, BreakBy.Q, tiers: [(10, 5, 2, 0)]);
        var result = Engine.Calculate(Order(10), [qty, mixed], Resources(stock: 1));
        Assert.Equal(PromotionReason.OutOfStock, Assert.Single(result.Rejected).Reason);
        Assert.Equal(2, result.Warnings.Count);
        Assert.Equal(5, result.DiscountTotal);
        Assert.Empty(Assert.Single(Assert.Single(result.Applied).Awards).Gifts);
    }

    [Fact]
    public void Deduct_flag_changes_later_amount_breakpoints_but_checkout_never_goes_negative()
    {
        var line = Offer(PromoBy.A, tiers: [(1, 20, 0, 0)]);
        line.Program.DeductDiscountedAmountOfQuantity = true;
        var group = Offer(PromoBy.A, type: PromotionType.G, tiers: [(90, 5, 0, 0)]);
        var document = Offer(PromoBy.A, type: PromotionType.D, tiers: [(1, 81, 0, 0)]);
        var result = Calculate(Order(10), [document, group, line]);
        Assert.Equal(80, result.NetTotal);
        Assert.Equal(new[] { PromotionReason.AmountBelowBreakpoint, PromotionReason.DiscountExceedsAmount },
            result.Rejected.Select(x => x.Reason));
    }

    [Theory]
    [InlineData("""{"version":"1.0","root":{"type":"NOT","children":[]}}""", "RuleGroupChildren")]
    [InlineData("""{"version":"1.0","root":{"type":"ALL","children":[]}}""", "RuleGroupChildren")]
    [InlineData("""{"version":"1.0","root":{"type":"PREDICATE","dimension":"PRODUCT","operator":"IN","values":[{"code":"SP001"}]}}""", "RuleUom")]
    [InlineData("""{"version":"1.0","root":{"type":"PREDICATE","dimension":"DATE_RANGE","operator":"IN","values":[{"code":"2027-01-02"},{"code":"2026-01-01"}]}}""", "RuleDateRange")]
    [InlineData("""{"version":"1.0","root":{"type":"PREDICATE","dimension":"COMPANY","operator":"MATCH","values":[{"code":"A"},{"code":"B"}]}}""", "RuleMatchValue")]
    [InlineData("""{"version":"1.0","root":{"type":"PREDICATE","dimension":"COMPANY","operator":"NOPE","values":[{"code":"A"}]}}""", "RuleOperator")]
    public void Invalid_rule_has_an_addressable_node_error(string json, string reason)
    {
        var issue = Assert.Single(Validator.Validate(PromotionType.L, json).Issues);
        Assert.Equal("$.root", issue.Path);
        Assert.Equal(reason, issue.Code);
    }

    [Fact]
    public void Limit_depth_and_promotion_dimensions_even_when_nested_in_a_not()
    {
        var root = Pred("PRODUCT", "SP001", "BASE");
        for (var i = 0; i < 10; i++)
            root = new("NOT", [root]);
        Assert.Contains(Validator.Validate(PromotionType.L, Json(root)).Issues, x => x.Code == "RuleDepth");
        var issue = Assert.Single(Validator.Validate(PromotionType.D, Json(new("NOT", [Pred("PRODUCT", "SP001", "BASE")]))).Issues);
        Assert.Equal("$.root.children[0]", issue.Path);
        Assert.Equal("RuleDimension", issue.Code);
    }

    private static EngineOrder Order(decimal quantity) => new(Today, new TimeOnly(10, 0), CompanyId, null,
        new Dictionary<string, IReadOnlyList<DimensionValue>>
        {
            ["TERRITORY"] = [new(Guid.NewGuid(), "HCM"), new(Guid.NewGuid(), "NAM")]
        }, [new(1, Product, UnitId, quantity, 10)]);

    private static EngineResources Resources(decimal stock = 1000) => new(
        new Dictionary<Guid, EngineProduct> { [Product.Id] = Product, [Other.Id] = Other },
        [new(Guid.NewGuid(), Product.Id, WarehouseId, CompanyId, stock)], new Dictionary<Guid, EngineBudget>());
    private static EngineResult Calculate(EngineOrder order, IReadOnlyList<EngineOffer> offers) => Engine.Calculate(order, offers, Resources());
    private static PromotionReason Reject(EngineOrder order, EngineOffer offer) => Assert.Single(Calculate(order, [offer]).Rejected).Reason;
    private static RuleNode Pred(string dimension, string code, string? unit = null) =>
        new("PREDICATE", Dimension: dimension, Operator: "IN", UomCode: unit, Values: [new(Code: code)]);
    private static string Json(RuleNode root) => JsonSerializer.Serialize(new RuleTree(PromotionRules.Version, root), PromotionRules.Json);

    private static EngineOffer Offer(PromoBy kind, BreakBy by = BreakBy.A, PromotionType type = PromotionType.L, RuleNode? rule = null,
        (decimal Value, decimal Discount, decimal Gift, int MaxCount)[]? tiers = null, bool complete = true)
    {
        var program = new PromotionProgram(Guid.NewGuid())
        {
            Code = Guid.NewGuid().ToString("N"), Description = "Promotion", PromotionType = type,
            PromoBy = kind, BreakBy = by, FromDate = Today
        };
        if (rule is not null)
        {
            // The validator and engine operate on exactly the JSON stored by the promotion manager.
            program.SetRules(Json(rule), "test");
        }
        if (complete)
            program.Complete();
        var breaks = new List<PromotionBreak>();
        var gifts = new List<PromotionFreeItem>();
        foreach (var (value, discount, gift, maxCount) in tiers ?? [(1, 5, 0, 0)])
        {
            var tier = new PromotionBreak(Guid.NewGuid())
            {
                PromotionProgramId = program.Id, Idx = breaks.Count + 1, BreakValue = value, Discount = discount, MaxCount = maxCount
            };
            breaks.Add(tier);
            if (gift > 0)
                gifts.Add(new(Guid.NewGuid()) { PromotionProgramId = program.Id, PromotionBreakId = tier.Id,
                    ProductId = Product.Id, UomId = UnitId, Quantity = gift });
        }
        return new(program, breaks, gifts, new HashSet<Guid>());
    }
}
