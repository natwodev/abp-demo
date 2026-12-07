using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

public interface IPromotionExcelAppService : IApplicationService
{
    Task<IRemoteStreamContent> GetTemplateAsync();
    Task<IRemoteStreamContent> ExportAsync(PromotionListInput input);
    Task<IRemoteStreamContent> ExportOneAsync(Guid id);
    Task<PromotionExcelResultDto> CheckImportAsync(PromotionExcelInput input, CancellationToken cancellationToken = default);
    Task<PromotionExcelResultDto> ImportAsync(PromotionExcelInput input, CancellationToken cancellationToken = default);
}

public sealed record PromotionExcelInput(IRemoteStreamContent File, bool OverwriteOpen = false);
public sealed record PromotionExcelErrorDto(string Sheet, int? Row, string? Column, string Message);
public sealed record PromotionExcelResultDto(int ProgramCount, int ImportedCount, int ErrorCount,
    IReadOnlyList<PromotionExcelErrorDto> Errors)
{
    public bool IsValid => ErrorCount == 0;
    public IReadOnlyList<PromotionExcelErrorDto> Warnings { get; init; } = [];
}
