using System;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Auditing;

namespace AbpDemo.Promotions;

public class PromotionBreak(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public int Idx { get; set; }
    public string Description { get; set; } = "";
    public decimal BreakValue { get; set; }
    public decimal Discount { get; set; }
    public int MaxCount { get; set; }
    public decimal UpperLimit { get; set; }
    public Guid? PromotionBudgetId { get; set; }
    public ThresholdType? SuggestedThresholdType { get; set; }
    public decimal? SuggestedThresholdValue { get; set; }
}

public class PromotionFreeItem(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionBreakId { get; set; }
    public Guid PromotionProgramId { get; set; }
    public int Idx { get; set; }
    public Guid ProductId { get; set; }
    public Guid UomId { get; set; }
    public decimal Quantity { get; set; }
    public Guid? WarehouseId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
}

public class PromotionExclusion(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public Guid ExcludedPromotionProgramId { get; set; }
}

public class PromotionProduct(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? UomId { get; set; }
    public decimal? MinQuantity { get; set; }
}

public class PromotionProductBundle(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public Guid ProductId { get; set; }
    public Guid? UomId { get; set; }
    public decimal? Quantity { get; set; }
}

public class PromotionDimension(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public int DisplayOrder { get; set; }
    public DimensionType DimensionType { get; set; }
    public ProductBasedType ProductBasedType { get; set; }
    public string SupportedOperators { get; set; } = "";
    public string AllowedPromotionTypes { get; set; } = "";
}

public class PromotionPredicatePreset(Guid id) : CreationAuditedAggregateRoot<Guid>(id)
{
    public string Name { get; set; } = "";
    public string? Description { get; set; }
    public PromotionType PromotionType { get; set; }
    public string RuleTreeJson { get; set; } = "";
    public bool IsShared { get; set; }
}

public class PromotionBudget(Guid id) : Entity<Guid>(id), Volo.Abp.Domain.Entities.IHasConcurrencyStamp
{
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString("N");
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public BudgetAllocationTarget AllocateTo { get; set; }
    public BudgetUnit ApplyFor { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public BudgetStatus Status { get; set; }
    public decimal TotalBudget { get; set; }
    public decimal AllocatedBudget { get; set; }
    public decimal UsedBudget { get; set; }
    public decimal RemainingBudget { get; set; }
}

public class PromotionBudgetAllocation(Guid id) : Entity<Guid>(id)
{
    public Guid PromotionBudgetId { get; set; }
    public Guid? CompanyId { get; set; }
    public Guid? SalesPersonId { get; set; }
    public decimal AllocatedAmount { get; set; }
    public decimal UsedAmount { get; set; }
}

public class PromotionComment(Guid id) : CreationAuditedEntity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public string Text { get; set; } = "";
}

public class PromotionHistory(Guid id) : CreationAuditedEntity<Guid>(id)
{
    public Guid PromotionProgramId { get; set; }
    public PromotionAction Action { get; set; }
    public int? ApprovalOrder { get; set; }
    public string? ApprovalLevelName { get; set; }
    public int? SubmissionNo { get; set; }
    public string? Note { get; set; }
}
