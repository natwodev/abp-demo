using System;
using System.Threading.Tasks;
using Volo.Abp.BlobStoring;
using Volo.Abp.Domain.Entities;

namespace AbpDemo.Promotions;

[BlobContainerName("promotion-images")]
public class PromotionImageContainer;

public class PromotionImage(Guid id) : Entity<Guid>(id)
{
    public Guid ProgramId { get; set; }
    public string FileName { get; set; } = "";
    public string ContentType { get; set; } = "";
    public long Size { get; set; }
    public string BlobName { get; set; } = "";
    public int SortOrder { get; set; }
}

public interface IPromotionWriteLock
{
    Task<bool> TryLockEditableAsync(Guid id, string concurrencyStamp);
    Task<bool> TryLockDeletableAsync(Guid id, string concurrencyStamp);
}
