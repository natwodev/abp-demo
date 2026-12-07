using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Serialization;

namespace AbpDemo.Promotions;

public sealed record DimensionValue(Guid Id, string Code);
public sealed record EngineUom(Guid Id, string Code, decimal Rate);
public sealed record EngineProduct(Guid Id, string Code, decimal SalesPrice, Guid BaseUomId,
    IReadOnlyList<EngineUom> Units, IReadOnlyDictionary<string, IReadOnlyList<DimensionValue>> Attributes)
{
    public EngineUom? FindUnit(string code) => Units.FirstOrDefault(x =>
        code.Equals(PromotionRules.BaseUom, StringComparison.OrdinalIgnoreCase)
            ? x.Id == BaseUomId
            : code.Equals(x.Code, StringComparison.OrdinalIgnoreCase));
}

public sealed record EngineLine(int Idx, EngineProduct Product, Guid UomId, decimal Quantity, decimal UnitPrice)
{
    public decimal Amount => PromotionEngine.Money(Quantity * UnitPrice);
    public decimal BaseQuantity => Quantity * Product.Units.First(x => x.Id == UomId).Rate;
}

public sealed record EngineOrder(DateOnly Date, TimeOnly? Time, Guid CompanyId, Guid? SalesPersonId,
    IReadOnlyDictionary<string, IReadOnlyList<DimensionValue>> Attributes, IReadOnlyList<EngineLine> Lines,
    bool HasPriorOrder = false, IReadOnlySet<Guid>? UsedPrograms = null, bool IncludeOpen = false)
{
    public IReadOnlyDictionary<EngineGiftKey, IReadOnlyList<Guid>>? GiftSelections { get; init; }
    public bool ResolvePendingGifts { get; init; }
}

public sealed record EngineOffer(PromotionProgram Program, IReadOnlyList<PromotionBreak> Breaks,
    IReadOnlyList<PromotionFreeItem> FreeItems, IReadOnlySet<Guid> Exclusions);
public sealed record EngineStock(Guid Id, Guid ProductId, Guid WarehouseId, Guid CompanyId, decimal Quantity);
public sealed record EngineBudget(PromotionBudget Budget, IReadOnlyList<PromotionBudgetAllocation> Allocations);
public sealed record EngineResources(IReadOnlyDictionary<Guid, EngineProduct> Products,
    IReadOnlyList<EngineStock> Stock, IReadOnlyDictionary<Guid, EngineBudget> Budgets);
public sealed record EngineGift(Guid ProductId, Guid UomId, decimal Quantity, Guid WarehouseId,
    Guid? WarehouseLocationId, Guid StockId, decimal BaseQuantity);
public sealed record EngineCharge(Guid BudgetId, Guid? AllocationId, decimal Cost);
public sealed record EngineAward(Guid BreakId, string BreakDescription, int? LineIdx, decimal Times,
    decimal Discount, IReadOnlyList<EngineGift> Gifts, EngineCharge? Charge, PromotionAwardTrace? Trace = null);
public sealed record EngineApplied(Guid ProgramId, string Code, string Description, IReadOnlyList<EngineAward> Awards, string? Explanation = null);
public sealed record EngineRejected(Guid ProgramId, string Code, string Description, PromotionReason Reason,
    PromotionRejectionTrace? Trace = null, string? Explanation = null);
public sealed record EngineWarning(PromotionReason Reason, string? ProgramCode = null, Guid? ProductId = null)
{
    public PromotionRejectionTrace? Trace { get; init; }
    public string? Explanation { get; init; }
}
public sealed record EngineResult(decimal SubTotal, decimal DiscountTotal, decimal NetTotal,
    IReadOnlyDictionary<int, decimal> LineDiscounts, IReadOnlyList<EngineApplied> Applied,
    IReadOnlyList<EngineRejected> Rejected, IReadOnlyList<EngineWarning> Warnings)
{
    public IReadOnlyList<EngineGiftGroup> GiftGroups { get; init; } = [];

    /// <summary>Engine lỗi giữa chừng: kết quả chỉ còn tiền hàng, không có khuyến mãi nào.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool CalculationFailed { get; init; }
}
