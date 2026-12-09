using System;
using System.Collections.Generic;
using System.Linq;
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
    Task<SalesOrderDetailDto> CancelAsync(Guid id, string? concurrencyStamp = null);
    Task<SalesOrderEditorLookupsDto> GetEditorLookupsAsync();
    Task<SalesOrderCustomerDto> GetEditorCustomerAsync(Guid customerId);
    Task<SalesOrderPreviewDto> PreviewAsync(SalesOrderPreviewInput input);
    Task<SalesOrderDetailDto> SaveDraftAsync(Guid id, SalesOrderWriteInput input);
    Task<SalesOrderConfirmationDto> ConfirmOrderAsync(Guid id, SalesOrderWriteInput input);
    Task DeleteDraftAsync(Guid id, string concurrencyStamp);
    Task<SalesOrderDetailDto> DuplicateAsync(Guid id, Guid draftId);
}

public class SalesOrderInput
{
    public Guid CustomerId { get; set; }
    /// <summary>Trống: lấy loại đơn mặc định.</summary>
    public Guid? OrderTypeId { get; set; }
    /// <summary>Nhà phân phối; trống: lấy của khách hàng. Khác nhà phân phối của khách thì bị từ chối.</summary>
    public Guid? CompanyId { get; set; }
    public DateOnly OrderDate { get; set; }
    public TimeOnly? OrderTime { get; set; }
    public Guid? PromotionChannelId { get; set; }
    public Guid? WarehouseLocationId { get; set; }
    public bool IncludeOpen { get; set; }
    public string? Note { get; set; }
    public List<SalesOrderLineInput> Lines { get; set; } = [];
    /// <summary>
    /// Lựa chọn hàng tặng của màn «Thử tính khuyến mãi» (thử tính và lưu đơn). Trống (null): cộng mọi hàng tặng như cũ.
    /// Có giá trị (kể cả danh sách rỗng): chương trình bắt chọn quà chỉ cộng quà sau khi chọn, giống màn đơn hàng bán.
    /// </summary>
    public List<SalesOrderGiftSelectionDto>? GiftSelections { get; set; }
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
    public DateOnly? FromDate { get; set; }
    public DateOnly? ToDate { get; set; }
}

public sealed record SalesOrderListItemDto(Guid Id, string OrderNo, DateOnly OrderDate, Guid CustomerId,
    string CustomerName, decimal SubTotal, decimal DiscountTotal, decimal NetTotal, SalesOrderStatus Status, string? Channel = null)
{
    public string? OrderType { get; init; }
    public string? Company { get; init; }
}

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
    public string? ConcurrencyStamp { get; init; }
    public Guid? OrderTypeId { get; init; }
    /// <summary>Đơn thuộc loại không tính khuyến mãi.</summary>
    public bool PromotionSkipped { get; init; }
    /// <summary>Lời nhắc sắp hết số, chỉ có ở lượt lưu vừa cấp số đơn.</summary>
    public string? NumberingWarning { get; init; }
    public IReadOnlyList<SalesOrderGiftSelectionDto> GiftSelections { get; init; } = [];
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
public sealed record PromotionWarningDto(PromotionReason Reason, string? ProgramCode, Guid? ProductId, string Message)
{
    public PromotionRejectionTrace? Trace { get; init; }
}
public sealed record PromotionSimulationDto(decimal SubTotal, decimal DiscountTotal, decimal NetTotal,
    IReadOnlyList<SalesOrderLineDto> Lines, IReadOnlyList<PromotionAppliedDto> Applied,
    IReadOnlyList<PromotionRejectedDto> Rejected, IReadOnlyList<PromotionWarningDto> Warnings)
{
    /// <summary>Nhóm hàng tặng cần chọn; chỉ có khi lời gọi thử tính gửi kèm <see cref="SalesOrderInput.GiftSelections"/>.</summary>
    public IReadOnlyList<SalesOrderGiftGroupDto> GiftGroups { get; init; } = [];
    public bool NeedsGiftSelection => GiftGroups.Any(x => x.Pending);
}
