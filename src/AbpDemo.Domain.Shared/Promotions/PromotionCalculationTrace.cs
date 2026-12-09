using System;
using System.Collections.Generic;

namespace AbpDemo.Promotions;

/// <param name="UsedQuantity">Số lượng (theo đơn vị đếm) chương trình xét trước đã dùng để nhận quà, nên không đếm lại.
/// <c>CountingQuantity</c> là phần còn lại sau khi trừ.</param>
public sealed record PromotionLineTrace(int LineIdx, Guid ProductId, Guid FromUomId, decimal Quantity,
    Guid? CountingUomId, decimal? CountingQuantity, decimal EligibleAmount, decimal OriginalAmount,
    decimal? UsedQuantity = null);
public sealed record PromotionAwardTrace(decimal BasisValue, decimal BasisAmount, decimal BreakValue,
    decimal RemainingBeforeTier, int MaxCount, decimal GiftTimes, decimal? Percent, decimal? UncappedDiscount, decimal UpperLimit,
    BreakBy BreakBy, IReadOnlyList<PromotionLineTrace> Lines);
public sealed record PromotionRejectionTrace(DateOnly? EffectiveDate = null, decimal? Actual = null, decimal? Required = null,
    PromotionBudgetRejection? Budget = null, IReadOnlyList<Guid>? CountingUnits = null, decimal? UsedQuantity = null);

public enum BudgetRejectionCause { Insufficient, MissingAllocation, MissingBudget, Open, NotStarted, Expired, WrongUnit }
public sealed record PromotionBudgetRejection(Guid BudgetId, string? Code, string? Description, BudgetUnit? Unit,
    BudgetRejectionCause Cause, decimal Available, decimal? Required, BudgetAllocationTarget? AllocateTo = null,
    Guid? TargetId = null);
