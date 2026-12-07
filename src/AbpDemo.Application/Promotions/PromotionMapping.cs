using System;
using System.Collections.Generic;
using System.Linq;

namespace AbpDemo.Promotions;

internal static class PromotionMapping
{
    public static PromotionDto ToDto(PromotionProgram value, IEnumerable<PromotionBreak> breaks,
        IEnumerable<PromotionFreeItem> gifts, IEnumerable<Guid> exclusions)
    {
        var byBreak = gifts.ToLookup(x => x.PromotionBreakId);
        return new PromotionDto
        {
            Id = value.Id, Status = value.Status, DocStatus = value.DocStatus,
            ConcurrencyStamp = value.ConcurrencyStamp, RuleTreeVersion = value.RuleTreeVersion,
            RuleHash = value.RuleHash, CreationTime = value.CreationTime,
            Code = value.Code,
            Description = value.Description,
            PromotionType = value.PromotionType,
            ApplyFor = value.ApplyFor,
            PromoBy = value.PromoBy,
            BreakBy = value.BreakBy,
            PromoEndDate = value.PromoEndDate,
            FromDate = value.FromDate,
            ToDate = value.ToDate,
            PromoPriorityOrder = value.PromoPriorityOrder,
            SelectionMode = value.SelectionMode,
            ExclusivityGroupCode = value.ExclusivityGroupCode,
            AutoAddFreeItem = value.AutoAddFreeItem,
            ApplyOnlyThisPromo = value.ApplyOnlyThisPromo,
            FirstOrderByCustomer = value.FirstOrderByCustomer,
            FirstOrderByPromoProgram = value.FirstOrderByPromoProgram,
            DeductDiscountedAmountOfQuantity = value.DeductDiscountedAmountOfQuantity,
            PopupToSelectFreeItem = value.PopupToSelectFreeItem,
            AllowInSuggestions = value.AllowInSuggestions,
            SuggestionThresholdType = value.SuggestionThresholdType,
            SuggestionThresholdValue = value.SuggestionThresholdValue,
            RuleTreeJson = value.RuleTreeJson,
            ExcludedPromotionIds = exclusions.ToList(),
            Breaks = breaks.OrderBy(x => x.Idx).Select(x => new PromotionBreakDto
            {
                Id = x.Id, Idx = x.Idx, Description = x.Description, BreakValue = x.BreakValue,
                Discount = x.Discount, UpperLimit = x.UpperLimit, MaxCount = x.MaxCount,
                PromotionBudgetId = x.PromotionBudgetId, SuggestedThresholdType = x.SuggestedThresholdType,
                SuggestedThresholdValue = x.SuggestedThresholdValue,
                FreeItems = byBreak[x.Id].OrderBy(y => y.Idx).Select(y => new PromotionFreeItemDto
                {
                    Id = y.Id, Idx = y.Idx, ProductId = y.ProductId, UomId = y.UomId,
                    Quantity = y.Quantity, WarehouseId = y.WarehouseId, WarehouseLocationId = y.WarehouseLocationId
                }).ToList()
            }).ToList()
        };
    }

    public static void Apply(SavePromotionDto input, PromotionProgram target)
    {
        target.Code = input.Code ?? "";
        target.Description = input.Description ?? "";
        target.PromotionType = input.PromotionType;
        target.PromoBy = input.PromoBy;
        target.BreakBy = input.BreakBy;
        target.PromoEndDate = input.PromoEndDate;
        target.FromDate = input.FromDate;
        target.ToDate = input.ToDate;
        target.PromoPriorityOrder = input.PromoPriorityOrder;
        target.SelectionMode = input.SelectionMode;
        target.ExclusivityGroupCode = input.ExclusivityGroupCode;
        target.AutoAddFreeItem = input.AutoAddFreeItem;
        target.ApplyOnlyThisPromo = input.ApplyOnlyThisPromo;
        target.FirstOrderByCustomer = input.FirstOrderByCustomer;
        target.FirstOrderByPromoProgram = input.FirstOrderByPromoProgram;
        target.DeductDiscountedAmountOfQuantity = input.DeductDiscountedAmountOfQuantity;
        target.PopupToSelectFreeItem = input.PopupToSelectFreeItem;
        target.AllowInSuggestions = input.AllowInSuggestions;
        target.SuggestionThresholdType = input.SuggestionThresholdType;
        target.SuggestionThresholdValue = input.SuggestionThresholdValue;
        target.ApplyFor = string.IsNullOrWhiteSpace(input.ApplyFor)
            ? target.PromotionType == PromotionType.D ? "C" : "P"
            : input.ApplyFor.Trim().ToUpperInvariant();
    }
}
