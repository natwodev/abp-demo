using System;
using System.Threading.Tasks;

namespace AbpDemo.Promotions;

public interface IPromotionBudgetWriteLock
{
    Task<bool> TryLockAsync(Guid id, string stamp);
    Task<bool> TryLockEligibleAsync(Guid id, PromoBy promoBy, DateOnly date);
}
