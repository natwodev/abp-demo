using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Catalog;

public class PromotionCatalog : DomainService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    public async Task<Dictionary<Guid, EngineProduct>> GetProductsAsync()
    {
        var units = (await Repository<UnitOfMeasure>().GetListAsync()).ToDictionary(x => x.Id);
        var productUnits = (await Repository<ProductUom>().GetListAsync()).ToLookup(x => x.ProductId);
        var classes = (await Repository<ProductClass>().GetListAsync()).ToDictionary(x => x.Id);
        var hierarchies = (await Repository<ProductHierarchy>().GetListAsync()).ToDictionary(x => x.Id);
        var groups = (await Repository<ProductGroup>().GetListAsync()).ToDictionary(x => x.Id);
        var items = (await Repository<ProductGroupItem>().GetListAsync()).ToLookup(x => x.ProductId);
        return (await Repository<Product>().GetListAsync()).ToDictionary(x => x.Id, product => new EngineProduct(
            product.Id, product.Code, product.SalesPrice, product.BaseUomId,
            productUnits[product.Id].Select(x => new EngineUom(x.UomId, units[x.UomId].Code, x.ConversionRate)).ToList(),
            new Dictionary<string, IReadOnlyList<DimensionValue>>
            {
                ["PRODUCT_CLASS"] = Ancestors(classes, product.ProductClassId, x => x.ParentId, x => x.Code),
                ["PRODUCT_HIERARCHY"] = product.ProductHierarchyId is { } hierarchyId
                    ? Ancestors(hierarchies, hierarchyId, x => x.ParentId, x => x.Code) : [],
                ["PRODUCT_GROUP"] = items[product.Id].Select(x =>
                    new DimensionValue(x.ProductGroupId, groups[x.ProductGroupId].Code)).ToList()
            }));
    }

    public async Task<IReadOnlyDictionary<string, IReadOnlyList<DimensionValue>>> GetCustomerAttributesAsync(
        Customer customer, Guid? channel, Guid? location)
    {
        var territories = (await Repository<Territory>().GetListAsync()).ToDictionary(x => x.Id);
        var channels = (await Repository<SalesChannel>().GetListAsync()).ToDictionary(x => x.Id);
        var groupIds = (await Repository<CustomerGroupItem>().GetListAsync(x => x.CustomerId == customer.Id))
            .Select(x => x.CustomerGroupId).ToArray();
        var groups = await Repository<CustomerGroup>().GetListAsync(x => groupIds.Contains(x.Id));
        return new Dictionary<string, IReadOnlyList<DimensionValue>>
        {
            ["COMPANY"] = await Value<Company>(customer.CompanyId, x => x.Code),
            ["CUSTOMER"] = [new(customer.Id, customer.Code)],
            ["CUSTOMER_GROUP"] = groups.Select(x => new DimensionValue(x.Id, x.Code)).ToList(),
            ["CUSTOMER_PRICE_CLASS"] = await Value<CustomerClass>(customer.CustomerClassId, x => x.Code),
            ["LOCATION"] = await Value<WarehouseLocation>(location, x => x.Code),
            ["PROMOTION_CHANNEL"] = await Value<PromotionChannel>(channel, x => x.Code),
            ["SALES_PERSON"] = await Value<SalesPerson>(customer.SalesPersonId, x => x.Code),
            ["TERRITORY"] = Ancestors(territories, customer.TerritoryId, x => x.ParentId, x => x.Code),
            ["SALES_CHANNEL"] = Ancestors(channels, customer.SalesChannelId, x => x.ParentId, x => x.Code)
        };
    }

    private async Task<IReadOnlyList<DimensionValue>> Value<T>(Guid? id, Func<T, string> code) where T : class, IEntity<Guid>
    {
        if (id is not { } key || await Repository<T>().FindAsync(key) is not { } entity)
            return [];
        return [new(key, code(entity))];
    }

    private static List<DimensionValue> Ancestors<T>(IReadOnlyDictionary<Guid, T> entries, Guid id,
        Func<T, Guid?> parent, Func<T, string> code)
    {
        var result = new List<DimensionValue>();
        var visited = new HashSet<Guid>();
        Guid? current = id;
        while (current is { } key && visited.Add(key) && entries.TryGetValue(key, out var item))
        {
            result.Add(new(key, code(item)));
            current = parent(item);
        }
        return result;
    }
}
