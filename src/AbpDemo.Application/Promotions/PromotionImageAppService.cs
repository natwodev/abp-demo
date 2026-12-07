using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Auditing;
using Volo.Abp.BlobStoring;
using Volo.Abp.Content;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

[RemoteService(false)]
[Authorize(AbpDemoPermissions.Promotions.Default)]
public class PromotionImageAppService(IRepository<PromotionProgram, Guid> programs, IRepository<PromotionImage, Guid> images,
    IBlobContainer<PromotionImageContainer> blobs, IPromotionWriteLock writeLock) : AbpDemoAppService, IPromotionImageAppService
{
    public virtual async Task<IReadOnlyList<PromotionImageDto>> GetListAsync(Guid id)
    {
        await programs.GetAsync(id);
        return (await images.GetListAsync(x => x.ProgramId == id)).OrderBy(x => x.SortOrder).Select(Map).ToList();
    }

    [Authorize(AbpDemoPermissions.Promotions.Update)]
    [UnitOfWork(true)]
    [DisableAuditing]
    public virtual async Task<PromotionImageDto> UploadAsync(Guid id, IRemoteStreamContent file,
        CancellationToken cancellationToken = default)
    {
        using var content = await PromotionFile.ReadAsync(file, PromotionErrorCodes.ImageSize, cancellationToken);
        var type = PromotionFile.ImageContentType(content.GetBuffer().AsSpan(0, (int)content.Length));
        await LockAsync(id);
        var existing = await images.GetListAsync(x => x.ProgramId == id, cancellationToken: cancellationToken);
        if (existing.Count >= 10)
            throw new BusinessException(PromotionErrorCodes.ImageLimit);

        var imageId = GuidGenerator.Create();
        var name = Path.GetFileName((file.FileName ?? "").Replace('\\', '/')).Trim();
        name = new string(name.Where(x => !char.IsControl(x)).Take(255).ToArray());
        var image = new PromotionImage(imageId)
        {
            ProgramId = id, FileName = string.IsNullOrWhiteSpace(name) ? imageId.ToString("N") : name,
            ContentType = type, Size = content.Length, BlobName = imageId.ToString("N"),
            SortOrder = existing.Count == 0 ? 1 : existing.Max(x => x.SortOrder) + 1
        };
        await blobs.SaveAsync(image.BlobName, content, cancellationToken: cancellationToken);
        await images.InsertAsync(image, cancellationToken: cancellationToken);
        return Map(image);
    }

    [Authorize(AbpDemoPermissions.Promotions.Update)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id, Guid imageId)
    {
        await LockAsync(id);
        var image = await GetImageAsync(id, imageId);
        await blobs.DeleteAsync(image.BlobName);
        await images.DeleteAsync(image);
    }

    [DisableAuditing]
    public virtual async Task<IRemoteStreamContent> GetContentAsync(Guid id, Guid imageId)
    {
        await programs.GetAsync(id);
        var image = await GetImageAsync(id, imageId);
        var content = await blobs.GetOrNullAsync(image.BlobName)
            ?? throw new EntityNotFoundException(typeof(PromotionImage), imageId);
        return new RemoteStreamContent(content, image.FileName, image.ContentType);
    }

    private async Task LockAsync(Guid id)
    {
        var program = await programs.GetAsync(id);
        program.EnsureEditable();
        if (!await writeLock.TryLockEditableAsync(id, program.ConcurrencyStamp))
            throw new AbpDbConcurrencyException(L[PromotionErrorCodes.PromotionConcurrency]);
    }

    private async Task<PromotionImage> GetImageAsync(Guid id, Guid imageId) =>
        await images.FindAsync(x => x.ProgramId == id && x.Id == imageId)
        ?? throw new EntityNotFoundException(typeof(PromotionImage), imageId);

    private static PromotionImageDto Map(PromotionImage image) =>
        new(image.Id, image.FileName, image.ContentType, image.Size, image.SortOrder,
            $"/api/promotions/{image.ProgramId:D}/images/{image.Id:D}/content");
}
