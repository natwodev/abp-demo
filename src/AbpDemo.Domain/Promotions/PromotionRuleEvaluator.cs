using System;
using System.Collections.Generic;
using System.Linq;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Promotions;

public class PromotionRuleEvaluator : DomainService
{
    public sealed record Match(bool IsMatch, bool MissingRequired = false, string? UomCode = null);

    public Match Evaluate(RuleNode root, EngineOrder order, EngineLine? line, bool document = false) => VisitNode(root, order, line, document);

    internal static string DocumentQuantityUnit(RuleNode root) =>
        FindProductUnit(root) ?? PromotionRules.BaseUom;

    private static bool MatchesValue(RuleValue? value, DimensionValue candidate) =>
        Guid.TryParse(value?.Id, out var id)
            ? id == candidate.Id
            : string.Equals(value?.Code ?? value?.Id, candidate.Code, StringComparison.OrdinalIgnoreCase);

    public static bool MatchesAny(IReadOnlyList<RuleValue?> values, IReadOnlyList<DimensionValue> candidates) =>
        values.Any(v => candidates.Any(c => MatchesValue(v, c)));

    private static Match VisitNode(RuleNode node, EngineOrder order, EngineLine? line, bool document)
    {
        if (node.Type == "MUST_HAVE")
        {
            var found = node.Values!.All(v => RequiredQuantity(order, v!) >= v!.Quantity.GetValueOrDefault());
            return new(found, MissingRequired: !found);
        }

        if (node.Type == "PREDICATE")
            return Predicate(node, order, line, document);

        if (node.Type == "NOT")
        {
            var child = VisitNode(node.Children![0]!, order, line, document);
            return new(!child.IsMatch);
        }

        var matches = (node.Children ?? []).Select(x => VisitNode(x!, order, line, document)).ToList();
        if (node.Type == "ALL")
        {
            var ok = matches.All(x => x.IsMatch);
            return new(ok, !ok && matches.Where(x => !x.IsMatch).All(x => x.MissingRequired),
                ok ? matches.FirstOrDefault(x => x.UomCode is not null)?.UomCode : null);
        }

        var passed = matches.Where(x => x.IsMatch).ToList();
        return passed.Count > 0
            ? new(true, UomCode: passed.FirstOrDefault(x => x.UomCode is not null)?.UomCode)
            : new(false, matches.Any(x => x.MissingRequired));
    }

    private static Match Predicate(RuleNode node, EngineOrder order, EngineLine? line, bool document)
    {
        var values = node.Values!;
        var dimension = node.Dimension!;
        if (PromotionRules.IsProductDimension(dimension))
        {
            var found = document
                ? order.Lines.Any(x => MatchesProduct(node, x.Product))
                : line is not null && MatchesProduct(node, line.Product);
            return new(found, UomCode: found && !document ? node.UomCode : null);
        }

        var match = dimension switch
        {
            "DATE_RANGE" => PromotionRuleValidator.TryDates(values, out var from, out var to) &&
                order.Date >= from && order.Date <= to,
            "TIME_OF_DAY" => PromotionRuleValidator.TryTimes(values, out var start, out var end) &&
                order.Time is { } time && time >= start && time <= end,
            "DAY_OF_WEEK" => values.Any(v => v?.Code == PromotionRules.Weekdays[(int)order.Date.DayOfWeek]),
            _ => MatchesAny(values, order.Attributes.GetValueOrDefault(dimension) ?? [])
        };
        return new(node.Operator == "NOT_IN" ? !match : match);

    }

    private static bool MatchesProduct(RuleNode node, EngineProduct product)
    {
        var candidates = node.Dimension == "PRODUCT" ? [new DimensionValue(product.Id, product.Code)]
            : product.Attributes.GetValueOrDefault(node.Dimension!) ?? [];
        var inSet = MatchesAny(node.Values!, candidates);
        return node.Operator == "NOT_IN" ? !inSet : inSet;
    }

    // Customer and order predicates are unknown in the builder. Consider both outcomes for those predicates.
    internal static IEnumerable<string> PossibleQuantityUnits(RuleNode node, EngineProduct product)
    {
        var (_, units) = Possibilities(node);
        return units.Select(code => code ?? PromotionRules.BaseUom);

        (bool MayFail, HashSet<string?> Units) Possibilities(RuleNode rule)
        {
            if (rule.Type == "PREDICATE" && PromotionRules.IsProductDimension(rule.Dimension))
                return MatchesProduct(rule, product) ? (false, [rule.UomCode]) : (true, []);
            if (rule.Type is "PREDICATE" or "MUST_HAVE")
                return (true, [null]);

            var children = (rule.Children ?? []).Select(child => Possibilities(child!)).ToList();
            if (rule.Type == "NOT")
                return (children[0].Units.Count > 0, children[0].MayFail ? [null] : []);

            var all = rule.Type == "ALL";
            var canFail = all ? children.Any(x => x.MayFail) : children.All(x => x.MayFail);
            if (all && children.Any(x => x.Units.Count == 0))
                return (true, []);

            var units = new HashSet<string?>();
            var canReach = true;
            foreach (var child in children)
            {
                if (!canReach)
                    break;
                units.UnionWith(child.Units.Where(x => x is not null));
                canReach = child.Units.Contains(null) || (!all && child.MayFail);
            }
            if (canReach && (all || children.Any(x => x.Units.Contains(null))))
                units.Add(null);
            return (canFail, units);
        }
    }

    internal static decimal RequiredQuantity(EngineOrder order, RuleValue value)
    {
        return order.Lines.Where(x => MatchesValue(value, new(x.Product.Id, x.Product.Code)))
            .Sum(x =>
            {
                var unit = x.Product.FindUnit(value.UomCode!);
                return unit is { Rate: > 0 } ? x.BaseQuantity / unit.Rate : 0;
            });
    }

    private static string? FindProductUnit(RuleNode node)
    {
        if (node.Type == "PREDICATE" && PromotionRules.IsProductDimension(node.Dimension))
            return node.UomCode;
        return node.Children?.Select(x => FindProductUnit(x!)).FirstOrDefault(x => x is not null);
    }
}
