using System;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Entities.Auditing;

namespace AbpDemo.Sales;

public class SalesOrder(Guid id) : AuditedAggregateRoot<Guid>(id)
{
    public string OrderNo { get; set; } = "";
    public Guid CustomerId { get; set; }
    /// <summary>Trống với đơn lập trước khi có loại đơn hàng.</summary>
    public Guid? OrderTypeId { get; set; }
    public DateOnly OrderDate { get; set; }
    public TimeOnly? OrderTime { get; set; }
    public Guid? PromotionChannelId { get; set; }
    public Guid CompanyId { get; set; }
    public Guid? SalesPersonId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
    public decimal SubTotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal NetTotal { get; set; }
    public Promotions.SalesOrderStatus Status { get; set; }
    public string? Note { get; set; }
    public string? GiftSelectionsJson { get; set; }
}

public class SalesOrderLine(Guid id) : Entity<Guid>(id)
{
    public Guid SalesOrderId { get; set; }
    public int Idx { get; set; }
    public Guid ProductId { get; set; }
    public Guid UomId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public decimal DiscountAmount { get; set; }
    public bool IsFreeItem { get; set; }
    public Guid? PromotionProgramId { get; set; }
    public Guid? WarehouseId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
}

public class SalesOrderDiscount(Guid id) : Entity<Guid>(id)
{
    public Guid SalesOrderId { get; set; }
    public Guid PromotionProgramId { get; set; }
    public Guid PromotionBreakId { get; set; }
    public Guid? SalesOrderLineId { get; set; }
    public decimal DiscountAmount { get; set; }
    public Guid? FreeProductId { get; set; }
    public decimal? FreeQuantity { get; set; }
    public Guid? PromotionBudgetId { get; set; }
    public decimal BudgetCost { get; set; }
    public string Description { get; set; } = "";
}

public class PromotionApplicationLog(Guid id) : CreationAuditedEntity<Guid>(id)
{
    public Guid? SalesOrderId { get; set; }
    public Promotions.PromotionChangeType ChangeType { get; set; }
    public decimal DiscountDelta { get; set; }
    public decimal FreeItemDelta { get; set; }
    public string RawJson { get; set; } = "";
}
