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
    IEnumerable<EngineProduct> Products => [];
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

        if (p.PromotionType != PromotionType.D)
            text.Add(L("Basis:" + p.PromotionType));
        if (p.BreakBy == BreakBy.Q && p.PromoBy == PromoBy.P && p.PromotionType == PromotionType.D)
            text.Add(L("DocumentPercent"));
        if (p.PromoBy is PromoBy.A or PromoBy.P or PromoBy.AQ)
            text.Add(L("HighestTier"));
        if (p.PromoBy is PromoBy.Q or PromoBy.AQ)
            text.Add(L("CumulativeGifts"));

        var basis = p.BreakBy == BreakBy.Q && issues.Count == 0 ? DraftUnit(p.PromotionType, tree!.Root!, names) : default;
        if (basis.HasMissingConversion)
            text.Add(L("MissingQuantityUnit"));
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
                text.Add(L("Tier", Basis(tier.BreakValue, p.BreakBy, basis.Unit), string.Join(", ", benefits)));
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
                var from = Unit(line.FromUomId, names);
                var amount = Money(line.EligibleAmount);
                // Câu quy đổi nói số khách mua; phần đã dùng để nhận quà ở chương trình trước nói ở câu sau.
                var used = line.UsedQuantity ?? 0;
                var bought = line.CountingQuantity + used;
                if (bought is { } quantity && line.CountingUomId is { } countUnit && countUnit != line.FromUomId)
                    details.Add(L("CountedLine", product, Number(line.Quantity), from, Number(quantity), Unit(countUnit, names), amount));
                else
                    details.Add(L("PricedLine", product, Number(bought ?? line.Quantity), from, amount));
                if (used > 0 && line.CountingUomId is { } usedUnit)
                    details.Add(L("UsedQuantityLine", product, Number(used), Unit(usedUnit, names),
                        Number(line.CountingQuantity.GetValueOrDefault())));

                if (line.OriginalAmount != line.EligibleAmount)
                    details.Add(L("AdjustedLine", product, Money(line.OriginalAmount), amount));
            }

            var unit = SingleUnit(trace.Lines.Select(x => x.CountingUomId).OfType<Guid>(), names);
            var threshold = Basis(trace.BreakValue, trace.BreakBy, unit);
            details.Add(trace.BreakBy == BreakBy.A
                ? L("ReachedAmountTier", award.BreakDescription, Money(trace.BasisValue), threshold)
                : L("ReachedTier", award.BreakDescription, threshold));
            if (award.Discount > 0)
                details.Add(Discount(award, trace));

            if (trace.GiftTimes > 0)
            {
                var gifts = award.Gifts.GroupBy(x => (x.ProductId, x.UomId))
                    .Select(x => Item(x.Sum(y => y.Quantity), x.Key.ProductId, x.Key.UomId, names));
                details.Add(L("GiftCalculation", Basis(trace.RemainingBeforeTier, trace.BreakBy, unit),
                    Number(trace.GiftTimes), threshold, string.Join(", ", gifts)));
                if (trace.MaxCount > 0 && trace.GiftTimes == trace.MaxCount &&
                    decimal.Floor(trace.RemainingBeforeTier / trace.BreakValue) > trace.MaxCount)
                    details.Add(L("GiftCountLimit", trace.MaxCount));
            }

            if (award.Charge is { } charge && budgets.TryGetValue(charge.BudgetId, out var budget))
            {
                var cost = BudgetValue(charge.Cost, budget.Budget.ApplyFor);
                details.Add(L(charge.AllocationId.HasValue ? "AllocatedCharge" : "Charge", budget.Budget.Description, cost));
            }
        }
        return string.Join(" ", details);
    }

    public string DescribeRejected(EngineRejected rejected, IPromotionReferenceNames names)
    {
        if (rejected.Trace?.Budget is { } budget)
            return DescribeBudgetRejection(budget, names);
        if (rejected.Trace is { EffectiveDate: { } date })
            return L(rejected.Reason == PromotionReason.Expired ? "Expired" : "NotYetActive", Date(date));
        if (rejected.Trace is { Actual: { } actual, Required: { } required } trace)
        {
            var basis = rejected.Reason == PromotionReason.AmountBelowBreakpoint ? BreakBy.A : BreakBy.Q;
            var unit = SingleUnit(trace.CountingUnits ?? [], names);
            var shortfall = L("Shortfall", Basis(actual, basis, unit), Basis(required, basis, unit), Basis(required - actual, basis, unit));
            return trace.UsedQuantity is { } used && used > 0
                ? shortfall + " " + L("ShortfallUsed", Basis(used, basis, unit)) : shortfall;
        }
        return localizer["Reason:" + rejected.Reason];
    }

    public string DescribeBudgetRejection(PromotionBudgetRejection budget, IPromotionReferenceNames names)
    {
        if (budget.Unit is not { } unit || budget.Required is not { } required)
            return L("BudgetRejected:MissingBudget");

        var title = $"{budget.Code} · {budget.Description}";
        var remaining = BudgetValue(budget.Available, unit);
        var cost = BudgetValue(required, unit);
        if (budget.AllocateTo is { } target)
        {
            var name = budget.TargetId is { } id
                ? names.Name(target == BudgetAllocationTarget.Company ? "COMPANY" : "SALESPERSON", id)
                : null;
            var owner = name is null ? L("BudgetTargetUnknown:" + target) : L("BudgetTarget:" + target, name);
            return L(budget.Cause == BudgetRejectionCause.Insufficient ? "BudgetRejected:AllocatedInsufficient" :
                "BudgetRejected:" + budget.Cause, title, remaining, cost, owner);
        }
        return L("BudgetRejected:" + budget.Cause, title, remaining, cost);
    }

    private string Discount(EngineAward award, PromotionAwardTrace trace)
    {
        var original = trace.UncappedDiscount ?? award.Discount;
        var capped = trace.UpperLimit > 0 && original > trace.UpperLimit;
        var beforeRounding = capped ? trace.UpperLimit : original;
        var sentence = trace.Percent is { } percent
            ? L("PercentCalculation", Number(percent), Money(trace.BasisAmount), Money(original))
            : L("FixedCalculation", Money(original));
        if (capped)
            sentence += L("Capped", Money(beforeRounding));
        if (award.Discount != beforeRounding)
            sentence += L("Rounded", Money(award.Discount));
        return sentence + ".";
    }

    private static (string? Unit, bool HasMissingConversion) DraftUnit(PromotionType type, RuleNode root,
        IPromotionReferenceNames names)
    {
        var documentUnit = PromotionRuleEvaluator.DocumentQuantityUnit(root);
        var unitIds = names.Products.SelectMany(product =>
            (type == PromotionType.D ? [documentUnit] : PromotionRuleEvaluator.PossibleQuantityUnits(root, product))
                .Select(code => product.FindUnit(code)?.Id)).ToList();
        var unit = type == PromotionType.D && documentUnit != PromotionRules.BaseUom
            ? names.Name("UOM", documentUnit) : SingleUnit(unitIds.OfType<Guid>(), names);
        return (unit, unitIds.Any(id => id is null));
    }

    private static string? SingleUnit(IEnumerable<Guid> ids, IPromotionReferenceNames names)
    {
        var units = ids.Distinct().Take(2).ToList();
        return units.Count == 1 ? names.Name("UOM", units[0]) : null;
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
    private string Basis(decimal value, BreakBy by, string? unit) =>
        by == BreakBy.A ? Money(value) : unit is null ? L("Count", Number(value)) : L("CountWithUnit", Number(value), unit);
    private string BudgetValue(decimal value, BudgetUnit unit) =>
        unit == BudgetUnit.Amount ? Money(value) : L("ChargeUnit:" + unit, Number(value));
    private string Money(decimal value) => L("Money", Number(value));
    private static string Number(decimal value) => value.ToString("#,##0.############################", CultureInfo.CurrentUICulture);
    private static string Date(DateOnly date) => date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
    private string L(string key, params object[] arguments) => localizer["Explanation:" + key, arguments];
}
