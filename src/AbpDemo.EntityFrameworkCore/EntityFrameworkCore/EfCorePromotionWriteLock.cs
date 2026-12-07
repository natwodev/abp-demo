using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Microsoft.EntityFrameworkCore;
using Volo.Abp.DependencyInjection;
using Volo.Abp.EntityFrameworkCore;

namespace AbpDemo.EntityFrameworkCore;

[ExposeServices(typeof(IPromotionWriteLock))]
public class EfCorePromotionWriteLock(IDbContextProvider<AbpDemoDbContext> context)
    : IPromotionWriteLock, ITransientDependency
{
    public async Task<bool> TryLockEditableAsync(Guid id, string concurrencyStamp)
    {
        // Acquire the row's write lock within this transaction without advancing the builder's stamp.
        var db = await context.GetDbContextAsync();
        var count = await db.PromotionPrograms
            .Where(x => x.Id == id && x.ConcurrencyStamp == concurrencyStamp &&
                (x.Status == PromotionStatus.Open || x.Status == PromotionStatus.Rejected))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConcurrencyStamp, x => x.ConcurrencyStamp));
        return count == 1;
    }
}
