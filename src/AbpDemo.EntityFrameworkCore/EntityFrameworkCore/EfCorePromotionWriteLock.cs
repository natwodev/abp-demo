using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Microsoft.EntityFrameworkCore;
using Volo.Abp.DependencyInjection;
using Volo.Abp.EntityFrameworkCore;

namespace AbpDemo.EntityFrameworkCore;

[ExposeServices(typeof(IPromotionWriteLock), typeof(IPromotionBudgetWriteLock))]
public class EfCorePromotionWriteLock(IDbContextProvider<AbpDemoDbContext> context)
    : IPromotionWriteLock, IPromotionBudgetWriteLock, ITransientDependency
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

    public async Task<bool> TryLockAsync(Guid id, string stamp)
    {
        var db = await context.GetDbContextAsync();
        var next = Guid.NewGuid().ToString("N");
        var count = await db.PromotionBudgets.Where(x => x.Id == id && x.ConcurrencyStamp == stamp)
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConcurrencyStamp, next));
        return count == 1;
    }

    public async Task<bool> TryLockEligibleAsync(Guid id, PromoBy promoBy, DateOnly date)
    {
        var units = Enum.GetValues<BudgetUnit>().Where(unit => PromotionRules.AcceptsBudget(promoBy, unit)).ToArray();
        var db = await context.GetDbContextAsync();
        var count = await db.PromotionBudgets.Where(x => x.Id == id && x.Status == BudgetStatus.Completed &&
                x.FromDate <= date && x.ToDate >= date && units.Contains(x.ApplyFor))
            .ExecuteUpdateAsync(set => set.SetProperty(x => x.ConcurrencyStamp, x => x.ConcurrencyStamp));
        return count == 1;
    }
}
