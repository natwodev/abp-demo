using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace AbpDemo.Sales;

public interface ISalesOrderAppService : IApplicationService
{
    Task<PromotionSimulationDto> SimulateAsync(SalesOrderInput input);
    Task<SalesOrderDetailDto> CreateAsync(SalesOrderInput input);
    Task<PagedResultDto<SalesOrderListItemDto>> GetListAsync(SalesOrderListInput input);
    Task<SalesOrderDetailDto> GetAsync(Guid id);
    Task<SalesOrderDetailDto> CancelAsync(Guid id);
}

public class SalesOrderInput
{
    public Guid CustomerId { get; set; }
    public DateOnly OrderDate { get; set; }
    public TimeOnly? OrderTime { get; set; }
    public Guid? PromotionChannelId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
    public bool IncludeOpen { get; set; }
    public string? Note { get; set; }
    public List<SalesOrderLineInput> Lines { get; set; } = [];
}

public class SalesOrderLineInput
{
    public Guid ProductId { get; set; }
    public Guid UomId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
}

public class SalesOrderListInput : PagedResultRequestDto
{
    public string? Search { get; set; }
    public SalesOrderStatus? Status { get; set; }
}

public sealed record SalesOrderListItemDto(Guid Id, string OrderNo, DateOnly OrderDate, Guid CustomerId,
    string CustomerName, decimal SubTotal, decimal DiscountTotal, decimal NetTotal, SalesOrderStatus Status);

public sealed record SalesOrderLineDto(Guid? Id, int Idx, Guid ProductId, string ProductCode, string ProductName,
    Guid UomId, string UomCode, decimal Quantity, decimal UnitPrice, decimal Amount, decimal Discount,
    bool IsFreeItem, Guid? PromotionProgramId, Guid? WarehouseId = null, Guid? WarehouseLocationId = null,
    string? UomName = null);
public sealed record SalesOrderDiscountDto(Guid Id, Guid PromotionProgramId, Guid PromotionBreakId, Guid? SalesOrderLineId,
    decimal DiscountAmount, Guid? FreeProductId, decimal? FreeQuantity, Guid? PromotionBudgetId, decimal BudgetCost, string Description);
public sealed record SalesOrderLogDto(Guid Id, DateTime CreationTime, PromotionChangeType ChangeType,
    decimal DiscountDelta, decimal FreeItemDelta, string RawJson);
public sealed record SalesOrderDetailDto(SalesOrderListItemDto Header, TimeOnly? OrderTime, Guid CompanyId,
    Guid? SalesPersonId, Guid? PromotionChannelId, Guid? WarehouseLocationId, string? Note,
    IReadOnlyList<SalesOrderLineDto> Lines, IReadOnlyList<SalesOrderDiscountDto> Discounts, IReadOnlyList<SalesOrderLogDto> Logs)
{
    public IReadOnlyList<PromotionAppliedDto> Applied { get; init; } = [];
    public IReadOnlyList<PromotionRejectedDto> Rejected { get; init; } = [];
}

public sealed record PromotionGiftResultDto(Guid ProductId, Guid UomId, decimal Quantity, Guid WarehouseId,
    Guid? WarehouseLocationId);
public sealed record PromotionAwardDto(Guid BreakId, string BreakDescription, int? LineIdx, decimal Times, decimal Discount,
    IReadOnlyList<PromotionGiftResultDto> Gifts, PromotionAwardTrace? Trace = null);
public sealed record PromotionAppliedDto(Guid ProgramId, string Code, string Description, string Explanation,
    IReadOnlyList<PromotionAwardDto> Awards);
public sealed record PromotionRejectedDto(Guid ProgramId, string Code, string Description, PromotionReason Reason, string Explanation)
{
    public PromotionRejectionTrace? Trace { get; init; }
}
public sealed record PromotionWarningDto(PromotionReason Reason, string? ProgramCode, Guid? ProductId, string Message);
public sealed record PromotionSimulationDto(decimal SubTotal, decimal DiscountTotal, decimal NetTotal,
    IReadOnlyList<SalesOrderLineDto> Lines, IReadOnlyList<PromotionAppliedDto> Applied,
    IReadOnlyList<PromotionRejectedDto> Rejected, IReadOnlyList<PromotionWarningDto> Warnings);
