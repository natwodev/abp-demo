using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using AbpDemo.Localization;
using Microsoft.Extensions.Localization;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Promotions;

public interface IPromotionReferenceNames
{
    string? Name(string kind, Guid id);
    string? Name(string kind, string code);
}

public class PromotionExplanation(IStringLocalizer<AbpDemoResource> localizer,
    PromotionRuleValidator validator) : DomainService
{
    public string DescribeProgram(EngineOffer offer, string ruleJson, IPromotionReferenceNames names)
    {
        var p = offer.Program;
        var text = new List<string>();
        if (p.FromDate != default)
            text.Add(p.PromoEndDate && p.ToDate is { } end
                ? L("Period", Date(p.FromDate), Date(end)) : L("Starts", Date(p.FromDate)));
        var (tree, issues) = validator.Validate(p.PromotionType, ruleJson);
        if (issues.Count > 0)
            text.Add(L("IncompleteConditions"));
        else
        {
            var rule = DescribeRule(tree!.Root, names);
            text.Add(rule.Length > 0 ? L("Conditions", rule) : L("AllCustomers"));
        }

        text.Add(L("Basis:" + p.PromotionType));
        text.Add(L(p.BreakBy == BreakBy.A ? "AmountBasis" : "QuantityBasis"));
        if (p.PromoBy == PromoBy.P)
            text.Add(L(p.PromotionType == PromotionType.D ? "DocumentPercent" : "EligiblePercent"));
        if (p.PromoBy is PromoBy.A or PromoBy.P or PromoBy.AQ)
            text.Add(L("HighestTier"));
        if (p.PromoBy is PromoBy.Q or PromoBy.AQ)
            text.Add(L("CumulativeGifts"));

        foreach (var tier in offer.Breaks.OrderByDescending(x => x.BreakValue).ThenBy(x => x.Idx))
        {
            var benefits = new List<string>();
            if (p.PromoBy == PromoBy.P)
                benefits.Add(L("PercentReward", Number(Math.Clamp(tier.Discount, 0, 100))));
            else if (p.PromoBy is PromoBy.A or PromoBy.AQ)
                benefits.Add(L("AmountReward", Money(tier.Discount)));
            if (p.PromoBy is PromoBy.Q or PromoBy.AQ)
            {
                var gifts = offer.FreeItems.Where(x => x.PromotionBreakId == tier.Id).Select(x =>
                {
                    var item = Item(x.Quantity, x.ProductId, x.UomId, names);
                    if (x.WarehouseLocationId is { } location && names.Name("LOCATION", location) is { } locationName)
                        return L("GiftAt", item, locationName);
                    return x.WarehouseId is { } warehouse && names.Name("WAREHOUSE", warehouse) is { } warehouseName
                        ? L("GiftAt", item, warehouseName) : item;
                }).ToList();
                if (gifts.Count > 0)
                    benefits.Add(L("GiftReward", string.Join(", ", gifts)));
                if (tier.MaxCount > 0)
                    benefits.Add(L("MaxCount", tier.MaxCount));
            }
            if (tier.UpperLimit > 0 && p.PromoBy != PromoBy.Q)
                benefits.Add(L("UpperLimit", Money(tier.UpperLimit)));
            if (tier.PromotionBudgetId is { } budgetId)
                benefits.Add(L("Budget", names.Name("BUDGET", budgetId) ?? L("UnknownReference")));
            if (benefits.Count > 0)
                text.Add(L("Tier", string.IsNullOrWhiteSpace(tier.Description) ? L("UnnamedTier") : tier.Description,
                    Basis(tier.BreakValue, p.BreakBy), string.Join(", ", benefits)));
        }

        if (p.FirstOrderByCustomer)
            text.Add(L("FirstOrder"));
        if (p.FirstOrderByPromoProgram)
            text.Add(L("FirstUse"));
        if (p.DeductDiscountedAmountOfQuantity)
            text.Add(L("DeductBasis"));
        if (p.ApplyOnlyThisPromo)
            text.Add(L("OnlyThisType"));
        text.Add(L(p.SelectionMode == SelectionMode.BestDeal ? "BestDeal" : "Stack"));
        if (!string.IsNullOrWhiteSpace(p.ExclusivityGroupCode))
            text.Add(L("ExclusiveGroup"));
        var exclusions = offer.Exclusions.Select(x => names.Name("PROMOTION", x)).OfType<string>().OrderBy(x => x).ToList();
        if (exclusions.Count > 0)
            text.Add(L("Excludes", string.Join(", ", exclusions)));
        text.Add(L("Priority", p.PromoPriorityOrder));
        return string.Join(Environment.NewLine, text);
    }

    public string DescribeApplied(EngineApplied applied, IPromotionReferenceNames names,
        IReadOnlyDictionary<Guid, EngineBudget> budgets)
    {
        var details = new List<string>();
        foreach (var award in applied.Awards)
        {
            if (award.Trace is not { } trace)
                continue;
            foreach (var line in trace.Lines)
            {
                var product = names.Name("PRODUCT", line.ProductId) ?? L("UnknownReference");
                if (line.CountingQuantity is { } quantity && line.CountingUomId is { } unit)
                {
                    details.Add(L("CountedLine", product, Number(line.Quantity), Unit(line.FromUomId, names),
                        Number(quantity), Unit(unit, names)));
                }
                else
                    details.Add(L("PricedLine", product, Money(line.EligibleAmount)));

                if (line.OriginalAmount != line.EligibleAmount)
                    details.Add(L("AdjustedLine", product, Money(line.OriginalAmount), Money(line.EligibleAmount)));
            }

            details.Add(L("ReachedTier", award.BreakDescription, Basis(trace.BreakValue, trace.BreakBy),
                Basis(trace.BasisValue, trace.BreakBy)));
            if (award.Discount > 0)
            {
                if (trace.Percent is { } percent)
                    details.Add(L("PercentCalculation", Number(percent), Money(trace.BasisAmount), Money(award.Discount)));
                else
                    details.Add(L("FixedCalculation", Money(award.Discount)));
                if (trace.UpperLimit > 0 && trace.UncappedDiscount > trace.UpperLimit)
                    details.Add(L("Capped", Money(trace.UpperLimit)));
            }

            if (trace.GiftTimes > 0)
            {
                var gifts = award.Gifts.GroupBy(x => (x.ProductId, x.UomId))
                    .Select(x => Item(x.Sum(y => y.Quantity), x.Key.ProductId, x.Key.UomId, names));
                details.Add(L("GiftCalculation", Basis(trace.RemainingBeforeTier, trace.BreakBy),
                    Number(trace.GiftTimes), string.Join(", ", gifts)));
                if (trace.MaxCount > 0)
                    details.Add(L("GiftCountLimit", trace.MaxCount));
            }

            if (award.Charge is { } charge && budgets.TryGetValue(charge.BudgetId, out var budget))
            {
                var cost = budget.Budget.ApplyFor == BudgetUnit.Amount ? Money(charge.Cost)
                    : L("ChargeUnit:" + budget.Budget.ApplyFor, Number(charge.Cost));
                details.Add(L(charge.AllocationId.HasValue ? "AllocatedCharge" : "Charge", budget.Budget.Description, cost));
            }
        }
        return string.Join(" ", details);
    }

    public string DescribeRejected(EngineRejected rejected)
    {
        if (rejected.Trace is { EffectiveDate: { } date })
            return L(rejected.Reason == PromotionReason.Expired ? "Expired" : "NotYetActive", Date(date));
        if (rejected.Trace is { Actual: { } actual, Required: { } required })
        {
            var basis = rejected.Reason == PromotionReason.AmountBelowBreakpoint ? BreakBy.A : BreakBy.Q;
            return L("Shortfall", Basis(actual, basis), Basis(required, basis), Basis(required - actual, basis));
        }
        return localizer["Reason:" + rejected.Reason];
    }

    private string DescribeRule(RuleNode? node, IPromotionReferenceNames names, int depth = 0)
    {
        if (node is null || depth > 10)
            return "";
        if (node.Type is "ALL" or "ANY" or "NOT")
        {
            var children = (node.Children ?? []).Select(x => DescribeRule(x, names, depth + 1))
                .Where(x => x.Length > 0).ToList();
            if (children.Count == 0)
                return "";
            if (node.Type == "NOT")
                return L("Negation", children[0]);
            return children.Count == 1 ? children[0] : "(" +
                string.Join(" " + L(node.Type == "ALL" ? "And" : "Or") + " ", children) + ")";
        }

        var values = (node.Values ?? []).OfType<RuleValue>().ToList();
        if (values.Count == 0)
            return "";
        if (node.Type == "MUST_HAVE")
            return L("MustHave", string.Join(", ", values.Select(x =>
                L("Item", Number(x.Quantity.GetValueOrDefault()), UnitCode(x.UomCode, names), RuleName(x, "PRODUCT", names)))));
        if (node.Dimension is not { } dim || !PromotionRules.Dimensions.Any(x => x.Code == dim))
            return "";
        if (dim == "DATE_RANGE" && PromotionRuleValidator.TryDates(node.Values!, out var fromDate, out var toDate))
            return L(node.Operator == "NOT_IN" ? "OutsideDates" : "BetweenDates", Date(fromDate), Date(toDate));
        if (dim == "TIME_OF_DAY" && PromotionRuleValidator.TryTimes(node.Values!, out var fromTime, out var toTime))
            return L(node.Operator == "NOT_IN" ? "OutsideHours" : "BetweenHours",
                fromTime.ToString("HH:mm", CultureInfo.InvariantCulture), toTime.ToString("HH:mm", CultureInfo.InvariantCulture));
        if (node.Operator is not ("IN" or "MATCH" or "EXISTS" or "NOT_IN"))
            return "";
        var description = L("Predicate", localizer["Dimension:" + dim].Value,
            L(node.Operator == "NOT_IN" ? "DoesNotMatch" : "Matches"),
            string.Join(", ", values.Select(x => RuleName(x, dim, names))));
        return PromotionRules.IsProductDimension(dim) && node.UomCode is not null
            ? L("PredicateWithUnit", description, UnitCode(node.UomCode, names)) : description;
    }

    private string RuleName(RuleValue value, string dimension, IPromotionReferenceNames names) =>
        (Guid.TryParse(value.Id, out var id) ? names.Name(dimension, id)
            : names.Name(dimension, value.Code ?? value.Id ?? "")) ?? value.Name ?? L("UnknownReference");

    private string Item(decimal quantity, Guid product, Guid unit, IPromotionReferenceNames names) =>
        L("Item", Number(quantity), Unit(unit, names), names.Name("PRODUCT", product) ?? L("UnknownReference"));
    private string Unit(Guid id, IPromotionReferenceNames names) => names.Name("UOM", id) ?? L("UnknownReference");
    private string UnitCode(string? code, IPromotionReferenceNames names) => code == PromotionRules.BaseUom
        ? localizer["Uom:BASE"] : names.Name("UOM", code ?? "") ?? L("UnknownReference");
    private string Basis(decimal value, BreakBy by) => by == BreakBy.A ? Money(value) : L("Count", Number(value));
    private string Money(decimal value) => L("Money", value.ToString("#,##0.##", CultureInfo.CurrentUICulture));
    private static string Number(decimal value) => value.ToString("#,##0.############################", CultureInfo.CurrentUICulture);
    private static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private string L(string key, params object[] arguments) => localizer["Explanation:" + key, arguments];
}
