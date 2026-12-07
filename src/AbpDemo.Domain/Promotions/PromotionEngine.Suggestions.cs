using System;
using System.Collections.Generic;
using System.Linq;

namespace AbpDemo.Promotions;

public partial class PromotionEngine
{
    public IReadOnlyList<EngineSuggestion> Suggest(EngineOrder order, IReadOnlyList<EngineOffer> offers,
        EngineResources resources, IReadOnlySet<Guid> activeProducts)
    {
        var prospective = order with { ResolvePendingGifts = true };
        var states = new Dictionary<Guid, PricingState>();
        var baseline = Calculate(prospective, offers, resources, (offer, state) => states[offer.Program.Id] = state);
        var suggestions = new List<EngineSuggestion>();
        foreach (var offer in offers.Where(x => x.Program.AllowInSuggestions && Gate(x.Program, order) is null))
        {
            if (!states.TryGetValue(offer.Program.Id, out var state))
                continue;
            var (tree, issues) = validator.Validate(offer.Program.PromotionType, offer.Program.RuleTreeJson);
            if (issues.Count > 0)
                continue;

            var candidates = SuggestionLines(order, resources, activeProducts).ToList();
            var root = tree!.Root!;
            var current = GetBasis(offer.Program, root, state, order).Groups;
            var existingAwards = baseline.Applied.FirstOrDefault(x => x.ProgramId == offer.Program.Id)?.Awards ?? [];
            var proposals = from tier in offer.Breaks
                            from line in candidates
                            let addition = Candidate(offer, tier, line, root, prospective, state, current, existingAwards)
                            where addition is not null
                            orderby addition.NewLine, tier.BreakValue, tier.Idx, addition.Line.UnitPrice * addition.Quantity
                            select (Tier: tier, Addition: addition);
            var suggestion = proposals.Select(x => VerifySuggestion(x.Addition, offer, x.Tier,
                    prospective, offers, resources))
                .FirstOrDefault(x => x is not null);
            if (suggestion is not null)
                suggestions.Add(suggestion);
        }
        return suggestions;
    }

    private static IEnumerable<EngineLine> SuggestionLines(EngineOrder order, EngineResources resources,
        IReadOnlySet<Guid> activeProducts)
    {
        foreach (var line in order.Lines)
            yield return line;

        var index = order.Lines.Max(x => x.Idx) + 1;
        foreach (var product in resources.Products.Values.Where(x => activeProducts.Contains(x.Id)).OrderBy(x => x.Code))
            foreach (var unit in product.Units.Where(x => x.Rate > 0).OrderBy(x => x.Id != product.BaseUomId).ThenBy(x => x.Code))
                if (!order.Lines.Any(x => x.Product.Id == product.Id && x.UomId == unit.Id))
                    yield return new(index, product, unit.Id, 0, Money(product.SalesPrice * unit.Rate));
    }

    private ProposedAddition? Candidate(EngineOffer offer, PromotionBreak tier, EngineLine line, RuleNode root,
        EngineOrder order, PricingState state, IReadOnlyList<Basis> current, IReadOnlyList<EngineAward> existing)
    {
        var program = offer.Program;
        if (tier.BreakValue <= 0 || !PromotionManager.Fits(line.UnitPrice, 2))
            return null;
        var lineIdx = program.PromotionType == PromotionType.L ? line.Idx : (int?)null;
        if (existing.Any(x => x.LineIdx == lineIdx && (x.BreakId == tier.Id || x.Trace?.BreakValue >= tier.BreakValue)))
            return null;

        var actual = current.FirstOrDefault(x => x.LineIdx == lineIdx)?.Value ?? 0;
        if (!WithinSuggestionThreshold(program, tier, actual))
            return null;

        // A single addition can also satisfy a product prerequisite on the same product.
        var required = RequiredAdditions(root, order, line).Append(0m).Distinct().Order().ToList();
        foreach (var minimum in required)
        {
            if (!CanAdd(line, minimum + 1))
                continue;
            var probe = GetBasis(program, root, state, AddQuantity(order, line, minimum + 1)).Groups
                .FirstOrDefault(x => x.LineIdx == lineIdx && x.Traces.Any(t => t.LineIdx == line.Idx));
            if (probe is null)
                continue;
            var trace = probe.Traces.First(x => x.LineIdx == line.Idx);
            var counting = line.Product.Units.FirstOrDefault(x => x.Id == trace.CountingUomId);
            var perUnit = program.BreakBy == BreakBy.A ? line.UnitPrice : counting is { Rate: > 0 }
                ? line.Product.Units.First(x => x.Id == line.UomId).Rate / counting.Rate : 0;
            if (perUnit <= 0)
                continue;
            var estimated = minimum + 1 + (tier.BreakValue - probe.Value) / perUnit;
            var quantity = RoundQuantity(Math.Max(Math.Max(minimum, estimated), 0.0001m));
            if (CanAdd(line, quantity))
                return new(line, quantity, lineIdx, line.Quantity == 0);
        }
        return null;
    }

    private static bool WithinSuggestionThreshold(PromotionProgram program, PromotionBreak tier, decimal actual)
    {
        var type = tier.SuggestedThresholdType ?? program.SuggestionThresholdType;
        var value = tier.SuggestedThresholdType.HasValue ? tier.SuggestedThresholdValue : program.SuggestionThresholdValue;
        return type switch
        {
            ThresholdType.Never => false,
            ThresholdType.Percent when value.HasValue => actual / tier.BreakValue * 100 >= value,
            ThresholdType.Quantity or ThresholdType.Amount when value.HasValue => tier.BreakValue - actual <= value,
            _ => true
        };
    }

    private static decimal RoundQuantity(decimal quantity) => decimal.Ceiling(quantity * 10_000) / 10_000;

    private static IEnumerable<decimal> RequiredAdditions(RuleNode node, EngineOrder order, EngineLine line)
    {
        if (node.Type == "MUST_HAVE")
        {
            foreach (var value in node.Values ?? [])
            {
                if (value is null || !PromotionRuleEvaluator.MatchesAny([value], [new(line.Product.Id, line.Product.Code)]) ||
                    line.Product.FindUnit(value.UomCode!) is not { Rate: > 0 } target)
                    continue;
                var rate = line.Product.Units.First(x => x.Id == line.UomId).Rate;
                var missing = value.Quantity.GetValueOrDefault() - PromotionRuleEvaluator.RequiredQuantity(order, value);
                if (missing > 0)
                    yield return RoundQuantity(missing * target.Rate / rate);
            }
        }
        foreach (var child in node.Children ?? [])
            if (child is not null)
                foreach (var addition in RequiredAdditions(child, order, line))
                    yield return addition;
    }

    private EngineSuggestion? VerifySuggestion(ProposedAddition addition, EngineOffer offer, PromotionBreak tier,
        EngineOrder order, IReadOnlyList<EngineOffer> offers, EngineResources resources)
    {
        // One extra input quantum covers a conversion or money rounding boundary.
        foreach (var quantity in new[] { addition.Quantity, addition.Quantity + 0.0001m })
        {
            if (!CanAdd(addition.Line, quantity))
                continue;
            var trial = AddQuantity(order, addition.Line, quantity);
            if (!PromotionManager.Fits(trial.Lines.Sum(x => x.Amount), 2))
                continue;
            var award = Calculate(trial, offers, resources).Applied.FirstOrDefault(x => x.ProgramId == offer.Program.Id)?
                .Awards.FirstOrDefault(x => x.BreakId == tier.Id && x.LineIdx == addition.AwardLine);
            if (award is not null)
                return new(offer.Program.Id, offer.Program.Description, addition.Line.Product.Id, addition.Line.UomId,
                    addition.NewLine ? null : addition.Line.Idx, quantity, award,
                    offer.Program.PopupToSelectFreeItem && offer.FreeItems.Count(x => x.PromotionBreakId == tier.Id) >= 2);
        }
        return null;
    }

    private static bool CanAdd(EngineLine line, decimal quantity) =>
        PromotionManager.Fits(line.Quantity + quantity, 4) && (line.Quantity + quantity < 1 ||
            line.UnitPrice <= 9_999_999_999_999_999.99m / (line.Quantity + quantity));

    private static EngineOrder AddQuantity(EngineOrder order, EngineLine line, decimal quantity)
    {
        var amended = line with { Quantity = line.Quantity + quantity };
        return order with
        {
            Lines = line.Quantity == 0 ? [.. order.Lines, amended] :
                order.Lines.Select(x => x.Idx == line.Idx ? amended : x).ToList()
        };
    }

    private sealed record ProposedAddition(EngineLine Line, decimal Quantity, int? AwardLine, bool NewLine);
}
