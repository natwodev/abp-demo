using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

public interface IPromotionImageAppService : IApplicationService
{
    Task<IReadOnlyList<PromotionImageDto>> GetListAsync(Guid id);
    Task<PromotionImageDto> UploadAsync(Guid id, IRemoteStreamContent file, CancellationToken cancellationToken = default);
    Task DeleteAsync(Guid id, Guid imageId);
    Task<IRemoteStreamContent> GetContentAsync(Guid id, Guid imageId);
}

public sealed record PromotionImageDto(Guid Id, string FileName, string ContentType, long Size, int SortOrder, string Url);
