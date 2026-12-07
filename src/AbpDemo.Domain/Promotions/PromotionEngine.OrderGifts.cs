using System;
using System.Collections.Generic;
using System.Linq;

namespace AbpDemo.Promotions;

public partial class PromotionEngine
{
    private static (EngineGiftGroup Group, PromotionBudgetRejection? RejectedBudget) ChooseGifts(
        AwardDraft draft, PromotionProgram program, EngineOrder order, EngineResources resources, PricingState state,
        List<EngineGift> gifts)
    {
        var key = new EngineGiftKey(draft.Break.Id, draft.Group.LineIdx);
        var chooseOne = program.PopupToSelectFreeItem && draft.Gifts.Count >= 2;
        var options = new List<EngineGiftOption>();
        PromotionBudgetRejection? optionRejection = null;
        foreach (var gift in draft.Gifts)
        {
            var quantity = gift.Quantity * draft.GiftTimes;
            var product = resources.Products.GetValueOrDefault(gift.ProductId);
            var available = product is null ? 0 : GiftAvailable(gift, product, order.CompanyId, state, resources.Stock);
            var canSelect = false;
            if (available >= quantity)
            {
                canSelect = TryCharge(draft, quantity, draft.GiftTimes, state.Copy(), program, order, resources,
                    out _, out var rejection);
                optionRejection ??= rejection;
            }
            options.Add(new(gift.Id, gift.ProductId, gift.UomId, quantity, available, canSelect));
        }
        var hasOptions = options.Any(x => x.CanSelect);
        var rejectedBudget = hasOptions ? null : optionRejection;
        var selection = order.GiftSelections!.GetValueOrDefault(key);
        var valid = selection is not null && (!chooseOne || selection.Count == 1) &&
            selection.Distinct().Count() == selection.Count &&
            selection.All(id => options.Any(x => x.Id == id && x.CanSelect));
        var receive = valid ? selection! : order.ResolvePendingGifts
            ? options.Where(x => x.CanSelect).Take(chooseOne ? 1 : options.Count).Select(x => x.Id).ToArray() : [];
        var trial = state.Copy();
        var accepted = new List<Guid>();
        foreach (var gift in draft.Gifts.Where(x => receive.Contains(x.Id)))
        {
            var quantity = gift.Quantity * draft.GiftTimes;
            if (!TryCharge(draft, gifts.Sum(x => x.Quantity) + quantity, draft.GiftTimes, state.Copy(),
                    program, order, resources, out _, out var rejection))
            {
                rejectedBudget ??= rejection;
                continue;
            }
            if (!TryReserveGift(gift, resources.Products[gift.ProductId], quantity, order.CompanyId, trial,
                    resources.Stock, out var reserved))
                continue;

            accepted.Add(gift.Id);
            gifts.AddRange(reserved);
        }

        if (valid && accepted.Count != receive.Count)
        {
            gifts.Clear();
            accepted.Clear();
            valid = false;
        }
        else
        {
            foreach (var gift in gifts)
                state.StockUsed[gift.StockId] = state.StockUsed.GetValueOrDefault(gift.StockId) + gift.BaseQuantity;
        }
        return (new(key, program.Id, program.Description, draft.Break.Description, chooseOne,
            hasOptions && !valid && !order.ResolvePendingGifts, options, valid ? accepted : []), rejectedBudget);
    }

    private static decimal GiftAvailable(PromotionFreeItem gift, EngineProduct product, Guid companyId,
        PricingState state, IReadOnlyList<EngineStock> stock)
    {
        var rate = product.Units.FirstOrDefault(x => x.Id == gift.UomId)?.Rate ?? 0;
        return rate <= 0 ? 0 : GiftStock(gift, companyId, stock).Sum(row =>
            decimal.Floor(Math.Max(0, row.Quantity - state.StockUsed.GetValueOrDefault(row.Id)) / rate * 10_000) / 10_000);
    }

    private static IEnumerable<EngineStock> GiftStock(PromotionFreeItem gift, Guid companyId,
        IReadOnlyList<EngineStock> stock) => stock.Where(x => x.ProductId == gift.ProductId &&
            (gift.WarehouseId.HasValue ? x.WarehouseId == gift.WarehouseId : x.CompanyId == companyId));
}
