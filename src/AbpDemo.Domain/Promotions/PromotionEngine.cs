using System;
using System.Collections.Generic;
using System.Linq;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Promotions;

public partial class PromotionEngine(PromotionRuleValidator validator, PromotionRuleEvaluator evaluator) : DomainService
{
    internal static decimal Money(decimal amount) => decimal.Round(amount, 2, MidpointRounding.AwayFromZero);

    public EngineResult Calculate(EngineOrder order, IReadOnlyList<EngineOffer> offers, EngineResources resources)
        => Calculate(order, offers, resources, null);

    private EngineResult Calculate(EngineOrder order, IReadOnlyList<EngineOffer> offers, EngineResources resources,
        Action<EngineOffer, PricingState>? inspect)
    {
        var state = new PricingState(order);
        var rankOrder = order with { ResolvePendingGifts = true };
        var ordered = offers.OrderBy(x => x.Program.PromotionType switch
            {
                PromotionType.L => 0, PromotionType.G => 1, _ => 2
            })
            .ThenByDescending(x => x.Program.ApplyOnlyThisPromo)
            .ThenBy(x => x.Program.PromoPriorityOrder)
            .ThenBy(x => x.Program.CreationTime).ThenBy(x => x.Program.Code, StringComparer.Ordinal).ToList();

        var ranked = ordered.Where(x => x.Program.SelectionMode == SelectionMode.BestDeal ||
            !string.IsNullOrWhiteSpace(x.Program.ExclusivityGroupCode))
            .Select(x => (x.Program, Quote: QuoteSafely(x, state, rankOrder, resources)))
            .Where(x => x.Quote.Reason is null)
            .OrderByDescending(x => Benefit(x.Quote, resources)).Select(x => x.Program).ToList();
        var bestDeal = new SelectionGroup(PromotionReason.NotBestDeal,
            ranked.Where(x => x.SelectionMode == SelectionMode.BestDeal).Select(x => x.Id).ToList());
        var exclusive = ordered.Select(x => x.Program).Where(x => !string.IsNullOrWhiteSpace(x.ExclusivityGroupCode))
            .Select(x => x.ExclusivityGroupCode!).Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(code => code, code => new SelectionGroup(PromotionReason.ExclusivityGroup,
                ranked.Where(x => string.Equals(x.ExclusivityGroupCode, code, StringComparison.OrdinalIgnoreCase))
                    .Select(x => x.Id).ToList()), StringComparer.OrdinalIgnoreCase);

        IEnumerable<SelectionGroup> Groups(PromotionProgram program)
        {
            if (program.SelectionMode == SelectionMode.BestDeal)
                yield return bestDeal;
            if (!string.IsNullOrWhiteSpace(program.ExclusivityGroupCode))
                yield return exclusive[program.ExclusivityGroupCode];
        }

        var applied = new List<EngineApplied>();
        var accepted = new List<EngineOffer>();
        var processed = new HashSet<Guid>();
        var rejected = new Dictionary<Guid, EngineRejected>();
        var warnings = new List<EngineWarning>();
        var giftGroups = new List<EngineGiftGroup>();
        int? firstDeferred = null;
        for (var index = 0; index < ordered.Count; index++)
        {
            var offer = ordered[index];
            var program = offer.Program;
            if (processed.Contains(program.Id))
                continue;
            var groups = Groups(program).ToList();
            var reason = Gate(program, order);
            var rejectionTrace = reason switch
            {
                PromotionReason.NotYetActive => new PromotionRejectionTrace(program.FromDate),
                PromotionReason.Expired => new PromotionRejectionTrace(program.ToDate),
                _ => null
            };
            if (reason is null && accepted.Any(x => x.Exclusions.Contains(program.Id) ||
                offer.Exclusions.Contains(x.Program.Id)))
                reason = PromotionReason.Excluded;
            if (reason is null && accepted.Any(x => x.Program.PromotionType == program.PromotionType &&
                (x.Program.ApplyOnlyThisPromo || program.ApplyOnlyThisPromo)))
                reason = PromotionReason.ExclusivityConflict;

            var groupWithWinner = groups.FirstOrDefault(x => x.HasWinner);
            if (reason is null && groupWithWinner is null && groups.Any(x => x.IsWaiting(program.Id, processed)))
            {
                firstDeferred ??= index;
                continue;
            }

            if (reason is null)
            {
                inspect?.Invoke(offer, state);
                if (groupWithWinner is not null && groupWithWinner.Candidates.Contains(program.Id))
                {
                    reason = groupWithWinner.Reason;
                }
                else
                {
                    var quote = QuoteSafely(offer, state, order, resources);
                    if (groupWithWinner is null)
                        giftGroups.AddRange(quote.GiftGroups);
                    warnings.AddRange(quote.Warnings);
                    reason = quote.Reason ?? groupWithWinner?.Reason;
                    rejectionTrace = quote.RejectionTrace;
                    if (reason is null)
                    {
                        state = quote.State!;
                        accepted.Add(offer);
                        applied.Add(new(program.Id, program.Code, program.Description, quote.Awards));
                        foreach (var group in groups)
                            group.HasWinner = true;
                    }
                }
            }
            processed.Add(program.Id);
            if (reason is { } rejection)
                rejected.Add(program.Id, new(program.Id, program.Code, program.Description, rejection, rejectionTrace));

            // A resolved candidate can release an earlier offer in either of its groups.
            if (groups.Count > 0 && firstDeferred is { } deferred)
            {
                index = deferred - 1;
                firstDeferred = null;
            }
        }
        var subtotal = order.Lines.Sum(x => x.Amount);
        var discount = state.Discounts.Values.Sum();
        return new(subtotal, discount, subtotal - discount, state.Discounts, applied,
            ordered.Where(x => rejected.ContainsKey(x.Program.Id)).Select(x => rejected[x.Program.Id]).ToList(), warnings)
        {
            GiftGroups = giftGroups
        };
    }

    private static PromotionReason? Gate(PromotionProgram program, EngineOrder order)
    {
        if (program.Status != PromotionStatus.Completed && !(order.IncludeOpen && program.Status.IsUnapproved()))
            return PromotionReason.PromotionInactive;
        if (order.Date < program.FromDate)
            return PromotionReason.NotYetActive;
        if (program.PromoEndDate && program.ToDate is null)
            return PromotionReason.ConfigurationError;
        if (program.PromoEndDate && order.Date > program.ToDate)
            return PromotionReason.Expired;
        if (program.FirstOrderByCustomer && order.HasPriorOrder)
            return PromotionReason.NotFirstOrder;
        if (program.FirstOrderByPromoProgram && order.UsedPrograms?.Contains(program.Id) == true)
            return PromotionReason.AlreadyUsed;
        return null;
    }

    private Quote QuoteSafely(EngineOffer offer, PricingState state, EngineOrder order, EngineResources resources)
    {
        try
        {
            return CalculateQuote(offer, state, order, resources);
        }
        catch (Exception exception) when (exception is ArithmeticException or InvalidOperationException or ArgumentException)
        {
            return Quote.Reject(PromotionReason.ConfigurationError,
                [new(PromotionReason.ConfigurationError, offer.Program.Code)]);
        }
    }

    private Quote CalculateQuote(EngineOffer offer, PricingState state, EngineOrder order, EngineResources resources)
    {
        var program = offer.Program;
        if (Gate(program, order) is { } gate)
            return Quote.Reject(gate);
        var (tree, issues) = validator.Validate(program.PromotionType, program.RuleTreeJson);
        if (issues.Count > 0 || offer.Breaks.Count == 0 || offer.Breaks.Any(x => x.BreakValue <= 0 || x.MaxCount < 0))
            return Quote.Reject(PromotionReason.ConfigurationError, [new(PromotionReason.ConfigurationError, program.Code)]);

        var (groups, reason) = GetBasis(program, tree!.Root!, state, order);
        if (reason is { } mismatch)
            return Quote.Reject(mismatch);
        var breaks = offer.Breaks.OrderByDescending(x => x.BreakValue).ThenBy(x => x.Idx).ThenBy(x => x.Id).ToList();
        var drafts = groups.SelectMany(group => BuildAwards(program.PromoBy, group, breaks, offer.FreeItems)).ToList();
        if (drafts.Count == 0)
        {
            var countingUnits = groups.SelectMany(x => x.Traces).Where(x => x.CountingQuantity.HasValue)
                .Select(x => x.CountingUomId).OfType<Guid>().Distinct().ToList();
            return Quote.Reject(program.BreakBy == BreakBy.A
                ? PromotionReason.AmountBelowBreakpoint : PromotionReason.QuantityBelowBreakpoint,
                trace: new(Actual: groups.Select(x => x.Value).DefaultIfEmpty(0).Max(), Required: breaks[^1].BreakValue,
                    CountingUnits: countingUnits));
        }

        // Preserve the simulator's charge validation. Sales orders charge only the gifts they receive.
        if (order.GiftSelections is null)
        {
            var trial = state.Copy();
            foreach (var draft in drafts)
                if (!TryCharge(draft, draft.Gifts.Sum(x => x.Quantity * draft.GiftTimes), draft.GiftTimes,
                    trial, program, order, resources, out _, out var rejectedBudget))
                    return Quote.Reject(PromotionReason.BudgetExhausted, trace: new(Budget: rejectedBudget));
        }

        var next = state.Copy();
        foreach (var draft in drafts)
            if (!next.TryDiscount(draft, program.DeductDiscountedAmountOfQuantity))
                return Quote.Reject(PromotionReason.DiscountExceedsAmount);

        var warnings = new List<EngineWarning>();
        var awards = new List<EngineAward>();
        var groupsToChoose = new List<EngineGiftGroup>();
        foreach (var draft in drafts)
        {
            var gifts = new List<EngineGift>();
            if (order.GiftSelections is not null && draft.Gifts.Count > 0 &&
                ((program.PopupToSelectFreeItem && draft.Gifts.Count >= 2) || !program.AutoAddFreeItem))
            {
                var (choice, rejectedGiftBudget) = ChooseGifts(draft, program, order, resources, next, gifts);
                groupsToChoose.Add(choice);
                if (rejectedGiftBudget is not null)
                    warnings.Add(new(PromotionReason.BudgetExhausted, program.Code)
                    {
                        Trace = new(Budget: rejectedGiftBudget)
                    });
                else if (choice.Options.All(x => !x.CanSelect))
                    warnings.Add(new(PromotionReason.OutOfStock, program.Code));
            }
            else
            {
                foreach (var gift in draft.Gifts)
                {
                    var quantity = gift.Quantity * draft.GiftTimes;
                    if (resources.Products.TryGetValue(gift.ProductId, out var product) &&
                        TryReserveGift(gift, product, quantity, order.CompanyId, next, resources.Stock, out var reserved))
                        gifts.AddRange(reserved);
                    else
                        warnings.Add(new(PromotionReason.OutOfStock, program.Code, gift.ProductId));
                }
            }

            if (draft.Discount == 0 && gifts.Count == 0)
                continue;
            var giftTimes = gifts.Count == 0 ? 0 : draft.GiftTimes;
            if (!TryCharge(draft, gifts.Sum(x => x.Quantity), giftTimes, next, program, order, resources,
                    out var charge, out var rejectedBudget))
                return Quote.Reject(PromotionReason.BudgetExhausted, warnings, new(Budget: rejectedBudget));
            awards.Add(new(draft.Break.Id, draft.Break.Description, draft.Group.LineIdx,
                Math.Max(draft.Discount > 0 ? 1 : 0, giftTimes), draft.Discount, gifts, charge,
                new(draft.Group.Value, draft.Group.Amount, draft.Break.BreakValue, draft.RemainingBeforeTier,
                    draft.Break.MaxCount, giftTimes, draft.Percent, draft.UncappedDiscount, draft.Break.UpperLimit,
                    program.BreakBy, draft.Group.Traces)));
        }

        var firstWarning = warnings.FirstOrDefault();
        var quote = awards.Count > 0
            ? new(next, awards, null, warnings)
            : groupsToChoose.Any(x => x.Pending) ? Quote.Reject(PromotionReason.GiftSelectionPending, warnings)
            : groupsToChoose.Any(x => x.Options.Any(y => y.CanSelect)) ? Quote.Reject(PromotionReason.GiftDeclined, warnings)
            : Quote.Reject(firstWarning?.Reason ?? PromotionReason.ConfigurationError, warnings, firstWarning?.Trace);
        return quote with { GiftGroups = groupsToChoose };
    }

    private (IReadOnlyList<Basis> Groups, PromotionReason? Reason) GetBasis(PromotionProgram program,
        RuleNode root, PricingState state, EngineOrder order)
    {
        var lines = new List<EligibleLine>();
        if (program.PromotionType == PromotionType.D)
        {
            var match = evaluator.Evaluate(root, order, null, document: true);
            if (!match.IsMatch)
                return ([], match.MissingRequired ? PromotionReason.MustHaveMissing : PromotionReason.RuleNotMatched);
            var unit = PromotionRuleEvaluator.DocumentQuantityUnit(root);
            lines.AddRange(order.Lines.Select(x => new EligibleLine(x, unit)));
        }
        else
        {
            var missingRequired = false;
            foreach (var line in order.Lines)
            {
                var match = evaluator.Evaluate(root, order, line);
                missingRequired |= match.MissingRequired;
                if (match.IsMatch)
                    lines.Add(new(line, match.UomCode ?? PromotionRules.BaseUom));
            }
            if (lines.Count == 0)
                return ([], missingRequired ? PromotionReason.MustHaveMissing : PromotionReason.RuleNotMatched);
        }

        var amounts = lines.Select(x => new
        {
            x.Line,
            x.UomCode,
            Amount = Math.Max(0, x.Line.Amount - state.Deduction(x.Line.Idx))
        }).ToList();
        var traces = amounts.Select(x =>
        {
            var unit = program.BreakBy == BreakBy.Q ? x.Line.Product.FindUnit(x.UomCode) : null;
            var counted = unit is { Rate: > 0 } ? x.Line.BaseQuantity / unit.Rate : (decimal?)null;
            return new PromotionLineTrace(x.Line.Idx, x.Line.Product.Id, x.Line.UomId, x.Line.Quantity,
                unit?.Id, counted, x.Amount, x.Line.Amount);
        }).ToList();
        var basis = traces.Select(x => (Trace: x, Value: program.BreakBy == BreakBy.A ? x.EligibleAmount : x.CountingQuantity))
            .Where(x => x.Value.HasValue).ToList();
        // A document percentage applies to the whole order, even when only some lines can be counted toward the tier.
        var documentPercent = program.PromotionType == PromotionType.D && program.PromoBy == PromoBy.P;
        var groups = program.PromotionType == PromotionType.L
            ? basis.Select(x => new Basis(x.Value.GetValueOrDefault(), x.Trace.EligibleAmount, [x.Trace.LineIdx],
                x.Trace.LineIdx, [x.Trace])).ToList()
            : [new Basis(basis.Sum(x => x.Value.GetValueOrDefault()),
                documentPercent ? traces.Sum(x => x.EligibleAmount) : basis.Sum(x => x.Trace.EligibleAmount),
                documentPercent ? traces.Select(x => x.LineIdx).ToList() : basis.Select(x => x.Trace.LineIdx).ToList(),
                null, documentPercent ? traces : basis.Select(x => x.Trace).ToList())];
        return (groups, null);
    }

    private static IEnumerable<AwardDraft> BuildAwards(PromoBy promoBy, Basis group, IReadOnlyList<PromotionBreak> breaks,
        IReadOnlyList<PromotionFreeItem> items)
    {
        var top = breaks.FirstOrDefault(x => x.BreakValue <= group.Value);
        if (top is null)
            yield break;
        var percent = promoBy == PromoBy.P ? Math.Clamp(top.Discount, 0, 100) : (decimal?)null;
        var discount = promoBy switch
        {
            PromoBy.P => group.Amount * percent!.Value / 100,
            PromoBy.A or PromoBy.AQ => top.Discount,
            _ => 0
        };
        var uncappedDiscount = discount;
        discount = Money(top.UpperLimit > 0 ? Math.Min(discount, top.UpperLimit) : discount);

        var remaining = group.Value;
        foreach (var tier in breaks)
        {
            var money = tier.Id == top.Id ? discount : 0;
            var times = promoBy is PromoBy.Q or PromoBy.AQ ? decimal.Floor(remaining / tier.BreakValue) : 0;
            if (tier.MaxCount > 0)
                times = Math.Min(times, tier.MaxCount);
            if (money > 0 || times > 0)
                yield return new(tier, group, money, times,
                    times > 0 ? items.Where(x => x.PromotionBreakId == tier.Id).OrderBy(x => x.Idx).ToList() : [],
                    remaining, money > 0 ? percent : null, money > 0 ? uncappedDiscount : null);
            remaining -= times * tier.BreakValue;
        }
    }

    private static bool TryCharge(AwardDraft draft, decimal giftQuantity, decimal times, PricingState state,
        PromotionProgram program, EngineOrder order, EngineResources resources, out EngineCharge? charge,
        out PromotionBudgetRejection? rejection)
    {
        charge = null;
        rejection = null;
        if (draft.Break.PromotionBudgetId is not { } id)
            return true;
        if (!resources.Budgets.TryGetValue(id, out var source))
        {
            rejection = new(id, null, null, null, BudgetRejectionCause.MissingBudget, 0, null);
            return false;
        }
        var budget = source.Budget;

        var cost = budget.ApplyFor switch
        {
            BudgetUnit.Amount => draft.Discount,
            BudgetUnit.Quantity => giftQuantity,
            _ => times > 0 ? times : 1
        };
        var available = Math.Min(budget.RemainingBudget, budget.TotalBudget - budget.UsedBudget) -
            state.BudgetUsed.GetValueOrDefault(id);
        var configuration = budget.Status != BudgetStatus.Completed ? BudgetRejectionCause.Open
            : order.Date < budget.FromDate ? BudgetRejectionCause.NotStarted
            : order.Date > budget.ToDate ? BudgetRejectionCause.Expired
            : !PromotionRules.AcceptsBudget(program.PromoBy, budget.ApplyFor) ? BudgetRejectionCause.WrongUnit
            : (BudgetRejectionCause?)null;
        if (configuration is { } cause)
        {
            rejection = Failure(cause, available);
            return false;
        }
        if (cost <= 0)
            return true;

        Guid? targetId = budget.AllocateTo == BudgetAllocationTarget.Company ? order.CompanyId : order.SalesPersonId;
        var allocation = targetId.HasValue ? source.Allocations.FirstOrDefault(x =>
            (budget.AllocateTo == BudgetAllocationTarget.Company ? x.CompanyId : x.SalesPersonId) == targetId) : null;
        var allocationAvailable = allocation is null ? available :
            allocation.AllocatedAmount - allocation.UsedAmount - state.AllocationUsed.GetValueOrDefault(allocation.Id);
        if (source.Allocations.Count > 0 && allocation is null)
            rejection = Failure(BudgetRejectionCause.MissingAllocation, 0, allocated: true);
        else if (allocationAvailable < cost && allocationAvailable <= available && allocation is not null)
            rejection = Failure(BudgetRejectionCause.Insufficient, allocationAvailable, allocated: true);
        else if (available < cost)
            rejection = Failure(BudgetRejectionCause.Insufficient, available);
        if (rejection is not null)
            return false;

        state.BudgetUsed[id] = state.BudgetUsed.GetValueOrDefault(id) + cost;
        if (allocation is not null)
            state.AllocationUsed[allocation.Id] = state.AllocationUsed.GetValueOrDefault(allocation.Id) + cost;
        charge = new(id, allocation?.Id, cost);
        return true;

        PromotionBudgetRejection Failure(BudgetRejectionCause why, decimal balance, bool allocated = false) =>
            new(id, budget.Code, budget.Description, budget.ApplyFor, why, Math.Max(0, balance), cost,
                allocated ? budget.AllocateTo : null,
                allocated ? budget.AllocateTo == BudgetAllocationTarget.Company ? order.CompanyId : order.SalesPersonId : null);
    }

    private static bool TryReserveGift(PromotionFreeItem gift, EngineProduct product, decimal quantity, Guid companyId,
        PricingState state, IReadOnlyList<EngineStock> stock, out List<EngineGift> reservations)
    {
        reservations = [];
        var rate = product.Units.FirstOrDefault(x => x.Id == gift.UomId)?.Rate ?? 0;
        var requested = quantity;
        if (requested <= 0 || rate <= 0)
            return false;
        var remaining = requested;
        foreach (var row in GiftStock(gift, companyId, stock)
            .OrderBy(x => x.WarehouseId).ThenBy(x => x.Id))
        {
            var available = row.Quantity - state.StockUsed.GetValueOrDefault(row.Id);
            var units = Math.Min(decimal.Floor(available / rate * 10_000) / 10_000, remaining);
            if (units <= 0)
                continue;
            var take = decimal.Ceiling(units * rate * 10_000) / 10_000;
            reservations.Add(new(gift.ProductId, gift.UomId, units, row.WarehouseId,
                gift.WarehouseLocationId, row.Id, take));
            remaining -= units;
            if (remaining == 0)
                break;
        }
        if (remaining > 0)
            return false;
        foreach (var row in reservations)
            state.StockUsed[row.StockId] = state.StockUsed.GetValueOrDefault(row.StockId) + row.BaseQuantity;
        return true;
    }

    private static decimal Benefit(Quote quote, EngineResources resources) => quote.Awards.Sum(x =>
        x.Discount + x.Gifts.Sum(g => resources.Products[g.ProductId].SalesPrice * g.BaseQuantity));

    private sealed record EligibleLine(EngineLine Line, string UomCode);
    private sealed record Basis(decimal Value, decimal Amount, IReadOnlyList<int> LineIndices, int? LineIdx,
        IReadOnlyList<PromotionLineTrace> Traces);
    private sealed record SelectionGroup(PromotionReason Reason, IReadOnlyList<Guid> Candidates)
    {
        public bool HasWinner { get; set; }

        public bool IsWaiting(Guid programId, HashSet<Guid> processed)
        {
            foreach (var candidate in Candidates)
                if (!processed.Contains(candidate))
                    return candidate != programId;
            return false;
        }
    }
    private sealed record AwardDraft(PromotionBreak Break, Basis Group, decimal Discount, decimal GiftTimes,
        IReadOnlyList<PromotionFreeItem> Gifts, decimal RemainingBeforeTier, decimal? Percent, decimal? UncappedDiscount);
    private sealed record Quote(PricingState? State, IReadOnlyList<EngineAward> Awards, PromotionReason? Reason,
        IReadOnlyList<EngineWarning> Warnings, PromotionRejectionTrace? RejectionTrace = null)
    {
        public IReadOnlyList<EngineGiftGroup> GiftGroups { get; init; } = [];

        public static Quote Reject(PromotionReason reason, IReadOnlyList<EngineWarning>? warnings = null,
            PromotionRejectionTrace? trace = null) => new(null, [], reason, warnings ?? [], trace);
    }

    private sealed class PricingState
    {
        private readonly IReadOnlyDictionary<int, decimal> amounts;
        public Dictionary<int, decimal> Discounts { get; }
        public Dictionary<int, decimal> BasisDeductions { get; }
        public Dictionary<Guid, decimal> BudgetUsed { get; } = new();
        public Dictionary<Guid, decimal> AllocationUsed { get; } = new();
        public Dictionary<Guid, decimal> StockUsed { get; } = new();

        public PricingState(EngineOrder order)
        {
            amounts = order.Lines.ToDictionary(x => x.Idx, x => x.Amount);
            Discounts = amounts.Keys.ToDictionary(x => x, _ => 0m);
            BasisDeductions = new(Discounts);
        }

        private PricingState(PricingState source)
        {
            amounts = source.amounts;
            Discounts = new(source.Discounts);
            BasisDeductions = new(source.BasisDeductions);
            BudgetUsed = new(source.BudgetUsed);
            AllocationUsed = new(source.AllocationUsed);
            StockUsed = new(source.StockUsed);
        }

        public PricingState Copy() => new(this);

        public decimal Deduction(int index) => BasisDeductions.GetValueOrDefault(index);

        public bool TryDiscount(AwardDraft draft, bool deductFromBasis)
        {
            if (draft.Discount == 0)
                return true;
            var remaining = draft.Discount;
            var totalCapacity = draft.Group.LineIndices.Sum(i => amounts[i] - Discounts[i]);
            if (remaining > totalCapacity)
                return false;

            foreach (var idx in draft.Group.LineIndices)
            {
                var available = amounts[idx] - Discounts[idx];
                if (available <= 0)
                    continue;
                var allocated = Math.Min(available, Money(remaining * available / totalCapacity));
                Discounts[idx] += allocated;
                if (deductFromBasis)
                    BasisDeductions[idx] += allocated;
                remaining -= allocated;
                totalCapacity -= available;
                if (remaining == 0)
                    break;
            }
            return true;
        }
    }
}
