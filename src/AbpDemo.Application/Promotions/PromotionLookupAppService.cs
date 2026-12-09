using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;

namespace AbpDemo.Promotions;

[Authorize(AbpDemoPermissions.Promotions.Default)]
public class PromotionLookupAppService : AbpDemoAppService, IPromotionLookupAppService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    public virtual async Task<IReadOnlyList<PromotionDimensionDto>> GetDimensionsAsync(PromotionType type)
    {
        var rows = await Repository<PromotionDimension>().GetListAsync();
        var names = PromotionRules.Dimensions.ToDictionary(x => x.Code, StringComparer.Ordinal);
        return rows.Where(x => names.TryGetValue(x.Code, out var definition) && definition.Allows(type)).OrderBy(x => x.DisplayOrder)
            .Select(x => new PromotionDimensionDto(x.Code, L["Dimension:" + x.Code],
                x.DisplayOrder, x.DimensionType, x.ProductBasedType, names[x.Code].Operators, names[x.Code].AllowedTypes)).ToList();
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetDimensionValuesAsync(string dimension, string? search = null)
    {
        IReadOnlyList<PromotionLookupDto> rows = dimension switch
        {
            "COMPANY" => await List<Company>(x => new(x.Id, x.Code, x.Name)),
            "CUSTOMER" => await GetCustomersAsync(),
            "CUSTOMER_GROUP" => await List<CustomerGroup>(x => new(x.Id, x.Code, x.Name)),
            "CUSTOMER_PRICE_CLASS" => await List<CustomerClass>(x => new(x.Id, x.Code, x.Name)),
            "LOCATION" => await List<WarehouseLocation>(x => new(x.Id, x.Code, x.Name)),
            "PRODUCT" => await GetProductsAsync(),
            "PRODUCT_CLASS" => await List<ProductClass>(x => new(x.Id, x.Code, x.Name, x.ParentId)),
            "PRODUCT_HIERARCHY" => await List<ProductHierarchy>(x => new(x.Id, x.Code, x.Name, x.ParentId)),
            "PRODUCT_GROUP" => await List<ProductGroup>(x => new(x.Id, x.Code, x.Name)),
            "PROMOTION_CHANNEL" => await List<PromotionChannel>(x => new(x.Id, x.Code, x.Name)),
            "SALES_CHANNEL" => await List<SalesChannel>(x => new(x.Id, x.Code, x.Name, x.ParentId)),
            "SALES_PERSON" => await List<SalesPerson>(x => new(x.Id, x.Code, x.Name)),
            "TERRITORY" => await List<Territory>(x => new(x.Id, x.Code, x.Name, x.ParentId)),
            "DAY_OF_WEEK" => PromotionRules.Weekdays.Skip(1).Append("SUN")
                .Select(x => new PromotionLookupDto(null, x, L["Day:" + x])).ToList(),
            "DATE_RANGE" or "TIME_OF_DAY" => [],
            _ => throw new BusinessException(PromotionErrorCodes.PromotionLookupDimension)
        };
        if (dimension == "DAY_OF_WEEK")
            return rows.Where(x => Matches(x, search)).ToList();
        if (dimension is not ("PRODUCT_CLASS" or "PRODUCT_HIERARCHY" or "SALES_CHANNEL" or "TERRITORY") || string.IsNullOrWhiteSpace(search))
            return Filter(rows, search);

        var entries = rows.ToDictionary(x => x.Id!.Value);
        var visible = new HashSet<Guid>();
        foreach (var match in rows.Where(x => Matches(x, search)))
        {
            var row = match;
            while (visible.Add(row.Id!.Value) && row.ParentId is { } parent && entries.TryGetValue(parent, out var next))
                row = next;
        }
        return rows.Where(x => visible.Contains(x.Id!.Value)).OrderBy(x => x.Code).ToList();
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetProductsAsync(string? search = null)
    {
        var rows = await Repository<Product>().GetListAsync(x => x.IsActive);
        return Filter(rows.Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, Price: x.SalesPrice,
            BaseUomId: x.BaseUomId)), search);
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetUnitsAsync(Guid? productId = null)
    {
        var units = await Repository<UnitOfMeasure>().GetListAsync();
        if (!productId.HasValue)
            return new[] { new PromotionLookupDto(null, PromotionRules.BaseUom, L["Uom:BASE"]) }
                .Concat(units.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name))).ToList();
        var conversions = (await Repository<ProductUom>().GetListAsync(x => x.ProductId == productId.Value))
            .ToDictionary(x => x.UomId, x => x.ConversionRate);
        return units.Where(x => conversions.ContainsKey(x.Id)).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, ConversionRate: conversions[x.Id])).ToList();
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetWarehousesAsync(Guid productId)
    {
        var ids = (await Repository<ProductWarehouse>().GetListAsync(x => x.ProductId == productId))
            .Select(x => x.WarehouseId).ToArray();
        return (await Repository<Warehouse>().GetListAsync(x => ids.Contains(x.Id))).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList();
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetLocationsAsync(Guid warehouseId) =>
        (await Repository<WarehouseLocation>().GetListAsync(x => x.WarehouseId == warehouseId))
            .OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.WarehouseId)).ToList();

    public virtual async Task<IReadOnlyList<PromotionBudgetLookupDto>> GetBudgetsAsync(PromoBy promoBy, DateOnly fromDate,
        Guid? programId = null)
    {
        var linked = programId is { } id
            ? (await Repository<PromotionBreak>().GetListAsync(x => x.PromotionProgramId == id && x.PromotionBudgetId.HasValue))
                .Select(x => x.PromotionBudgetId!.Value).Distinct().ToArray() : [];
        var units = Enum.GetValues<BudgetUnit>().Where(x => PromotionRules.AcceptsBudget(promoBy, x)).ToArray();
        var budgets = await Repository<PromotionBudget>().GetListAsync(x => linked.Contains(x.Id) ||
            (x.Status == BudgetStatus.Completed && x.FromDate <= fromDate && x.ToDate >= fromDate && units.Contains(x.ApplyFor)));
        return budgets.OrderBy(x => x.Code).Select(x => new PromotionBudgetLookupDto(x.Id, x.Code, x.Description,
            x.ApplyFor, x.TotalBudget - x.UsedBudget,
            x.Status == BudgetStatus.Completed && x.FromDate <= fromDate && x.ToDate >= fromDate && units.Contains(x.ApplyFor))).ToList();
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetExclusionsAsync(Guid? programId = null, string? search = null) =>
        Filter((await Repository<PromotionProgram>().GetListAsync(x => x.Id != programId))
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Description)), search);

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetCustomersAsync(string? search = null) =>
        Filter(await List<Customer>(x => new(x.Id, x.Code, x.Name)), search);

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetCustomerLocationsAsync(Guid customerId)
    {
        var customer = await Repository<Customer>().GetAsync(customerId);
        var warehouses = (await Repository<Warehouse>().GetListAsync(x => x.CompanyId == customer.CompanyId))
            .Select(x => x.Id).ToArray();
        return (await Repository<WarehouseLocation>().GetListAsync(x => warehouses.Contains(x.WarehouseId)))
            .OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.WarehouseId)).ToList();
    }

    private async Task<IReadOnlyList<PromotionLookupDto>> List<T>(Func<T, PromotionLookupDto> map) where T : class, IEntity<Guid> =>
        (await Repository<T>().GetListAsync()).Select(map).ToList();

    private static IReadOnlyList<PromotionLookupDto> Filter(IEnumerable<PromotionLookupDto> rows, string? search) =>
        rows.Where(x => Matches(x, search)).OrderBy(x => x.Code).ToList();

    private static bool Matches(PromotionLookupDto row, string? search) => string.IsNullOrWhiteSpace(search) ||
        row.Code.Contains(search.Trim(), StringComparison.OrdinalIgnoreCase) ||
        row.Name.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase);
}
