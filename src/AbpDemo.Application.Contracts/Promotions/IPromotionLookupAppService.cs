using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;

namespace AbpDemo.Promotions;

public sealed record PromotionLookupDto(Guid? Id, string Code, string Name, Guid? ParentId = null,
    decimal? Price = null, decimal? ConversionRate = null, Guid? BaseUomId = null);
public sealed record PromotionBudgetLookupDto(Guid Id, string Code, string Name, BudgetUnit Unit, decimal Remaining, bool IsEligible = true);
public sealed record PromotionDimensionDto(string Code, string Name, int DisplayOrder, DimensionType DimensionType,
    ProductBasedType ProductBasedType, IReadOnlyList<string> Operators, IReadOnlyList<string> AllowedPromotionTypes);

public interface IPromotionLookupAppService : IApplicationService
{
    Task<IReadOnlyList<PromotionDimensionDto>> GetDimensionsAsync(PromotionType type);
    Task<IReadOnlyList<PromotionLookupDto>> GetDimensionValuesAsync(string dimension, string? search = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetProductsAsync(string? search = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetUnitsAsync(Guid? productId = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetWarehousesAsync(Guid productId);
    Task<IReadOnlyList<PromotionLookupDto>> GetLocationsAsync(Guid warehouseId);
    Task<IReadOnlyList<PromotionBudgetLookupDto>> GetBudgetsAsync(PromoBy promoBy, DateOnly fromDate, Guid? programId = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetExclusionsAsync(Guid? programId = null, string? search = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetCustomersAsync(string? search = null);
    Task<IReadOnlyList<PromotionLookupDto>> GetCustomerLocationsAsync(Guid customerId);
}
