using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

public interface IPromotionBudgetAppService : IApplicationService
{
    Task<PagedResultDto<PromotionBudgetItemDto>> GetListAsync(PromotionBudgetListInput input);
    Task<PromotionBudgetDetailDto> GetAsync(Guid id);
    Task<PromotionBudgetTargetsDto> GetTargetsAsync();
    Task<PromotionBudgetDetailDto> CreateAsync(SavePromotionBudgetDto input);
    Task<PromotionBudgetDetailDto> UpdateAsync(Guid id, SavePromotionBudgetDto input);
    Task<PromotionBudgetDetailDto> CompleteAsync(Guid id, PromotionVersionDto version);
    Task<PromotionBudgetDetailDto> ReopenAsync(Guid id, PromotionVersionDto version);
    Task DeleteAsync(Guid id, string concurrencyStamp);
}

public interface IPromotionBudgetExcelAppService : IApplicationService
{
    Task<IRemoteStreamContent> GetTemplateAsync();
    Task<IRemoteStreamContent> ExportAsync(PromotionBudgetListInput input, Guid? id = null);
    Task<PromotionExcelResultDto> CheckImportAsync(PromotionExcelInput input, CancellationToken token = default);
    Task<PromotionExcelResultDto> ImportAsync(PromotionExcelInput input, CancellationToken token = default);
}

public sealed class PromotionBudgetListInput : PagedResultRequestDto
{
    public string? Search { get; set; }
    public BudgetStatus? Status { get; set; }
}

public sealed class SavePromotionBudgetDto
{
    public string? ConcurrencyStamp { get; set; }
    public string Code { get; set; } = "";
    public string Description { get; set; } = "";
    public BudgetAllocationTarget AllocateTo { get; set; }
    public BudgetUnit ApplyFor { get; set; }
    public DateOnly FromDate { get; set; }
    public DateOnly ToDate { get; set; }
    public decimal Total { get; set; }
    public List<SavePromotionBudgetAllocationDto> Allocations { get; set; } = [];
}

public sealed class SavePromotionBudgetAllocationDto
{
    public Guid TargetId { get; set; }
    public decimal Amount { get; set; }
}

public sealed record PromotionBudgetItemDto(Guid Id, string Code, string Description, BudgetAllocationTarget AllocateTo,
    BudgetUnit ApplyFor, DateOnly FromDate, DateOnly ToDate, BudgetStatus Status, decimal Total, decimal Allocated,
    decimal Used, decimal Remaining);
public sealed record PromotionBudgetAllocationDto(Guid TargetId, string Code, string Name, decimal Amount, decimal Used, bool HasUsage)
{
    public decimal Remaining => Amount - Used;
}
public sealed record PromotionBudgetLinkDto(Guid ProgramId, string Code, string Description, int Tier, string TierDescription)
{
    /// <summary>Chương trình đã hủy rồi bị xoá: vẫn hiện mã, tên nhưng không còn mở được.</summary>
    public bool ProgramDeleted { get; init; }
}
public sealed record PromotionBudgetUsageDto(string OrderNo, DateOnly Date, string Customer, string ProgramCode,
    string ProgramDescription, decimal Cost, SalesOrderStatus Status);
public sealed record PromotionBudgetDetailDto(PromotionBudgetItemDto Budget, string ConcurrencyStamp, bool HasUsage,
    IReadOnlyList<PromotionBudgetAllocationDto> Allocations, IReadOnlyList<PromotionBudgetLinkDto> UsedBy,
    IReadOnlyList<PromotionBudgetUsageDto> History);
public sealed record PromotionBudgetTargetsDto(IReadOnlyList<PromotionLookupDto> Companies, IReadOnlyList<PromotionLookupDto> Salespeople);
