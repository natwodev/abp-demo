using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.Products.Default)]
public class ProductAppService : CatalogAppService, IProductAppService
{
    public virtual async Task<PagedResultDto<ProductDto>> GetListAsync(ProductListInput input)
    {
        var query = await Repository<Product>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        if (input.ProductClassId is { } productClassId)
            query = query.Where(x => x.ProductClassId == productClassId);
        if (input.IsActive is { } active)
            query = query.Where(x => x.IsActive == active);
        if (input.ProductHierarchyId is { } hierarchyId)
        {
            var hierarchy = await Repository<ProductHierarchy>().GetListAsync();
            var ids = ProductHierarchyTools.Descendants(hierarchy, hierarchyId);
            query = query.Where(x => x.ProductHierarchyId.HasValue && ids.Contains(x.ProductHierarchyId.Value));
        }
        var total = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(total, await MapAsync(rows, Repository<UnitOfMeasure>(), Repository<ProductClass>(), Repository<ProductHierarchy>(),
            Repository<ProductUom>()));
    }

    public virtual async Task<ProductDto> GetAsync(Guid id)
    {
        var item = await Repository<Product>().GetAsync(id);
        return (await MapAsync([item], Repository<UnitOfMeasure>(), Repository<ProductClass>(), Repository<ProductHierarchy>(),
            Repository<ProductUom>())).Single();
    }

    public virtual async Task<ProductLookupsDto> GetLookupsAsync()
    {
        var classes = await Repository<ProductClass>().GetListAsync();
        var hierarchies = await Repository<ProductHierarchy>().GetListAsync();
        var units = await Repository<UnitOfMeasure>().GetListAsync();
        return new(classes.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.ParentId)).ToList(),
            hierarchies.OrderBy(x => x.Level).ThenBy(x => x.SortOrder).ThenBy(x => x.Code)
                .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.ParentId)).ToList(),
            units.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList());
    }

    [Authorize(AbpDemoPermissions.Products.Create)]
    [UnitOfWork(true)]
    public virtual async Task<ProductDto> CreateAsync(SaveProductDto input)
    {
        var item = new Product(GuidGenerator.Create());
        await SaveAsync(item, input, isNew: true);
        await Repository<Product>().InsertAsync(item, autoSave: true);
        await SaveConversionsAsync(item, input);
        return await GetAsync(item.Id);
    }

    [Authorize(AbpDemoPermissions.Products.Update)]
    [UnitOfWork(true)]
    public virtual async Task<ProductDto> UpdateAsync(Guid id, SaveProductDto input)
    {
        var item = await Repository<Product>().GetAsync(id);
        await SaveAsync(item, input, isNew: false);
        await Repository<Product>().UpdateAsync(item, autoSave: true);
        await SaveConversionsAsync(item, input);
        return await GetAsync(item.Id);
    }

    [Authorize(AbpDemoPermissions.Products.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<Product>().GetAsync(id);
        var (programs, presets) = await CountRuleUsageAsync("PRODUCT", id, item.Code);
        EnsureUnused(item.Name,
            (await Repository<ProductWarehouse>().CountAsync(x => x.ProductId == id), "CatalogUI:UsageWarehouses"),
            (await Repository<SalesOrderLine>().CountAsync(x => x.ProductId == id), "CatalogUI:UsageOrders"),
            (await Repository<SalesOrderDiscount>().CountAsync(x => x.FreeProductId == id), "CatalogUI:UsageOrders"),
            (await Repository<PromotionFreeItem>().CountAsync(x => x.ProductId == id), "CatalogUI:UsageGifts"),
            (await Repository<PromotionProduct>().CountAsync(x => x.ProductId == id), "CatalogUI:UsagePrograms"),
            (await Repository<PromotionProductBundle>().CountAsync(x => x.ProductId == id), "CatalogUI:UsagePrograms"),
            (await Repository<ProductGroupItem>().CountAsync(x => x.ProductId == id), "CatalogUI:UsageProductGroups"),
            (programs, "CatalogUI:UsagePrograms"), (presets, "CatalogUI:UsagePresets"));
        await Repository<ProductUom>().DeleteAsync(x => x.ProductId == id, autoSave: true);
        await Repository<Product>().DeleteAsync(item, autoSave: true);
    }

    internal static async Task<IReadOnlyList<ProductDto>> MapAsync(IReadOnlyList<Product> rows,
        IRepository<UnitOfMeasure, Guid> uoms, IRepository<ProductClass, Guid> classes,
        IRepository<ProductHierarchy, Guid> hierarchies, IRepository<ProductUom, Guid> conversions)
    {
        if (rows.Count == 0)
            return [];
        var products = rows.ToList();
        var productIds = products.Select(x => x.Id).ToArray();
        var unitMap = (await uoms.GetListAsync()).ToDictionary(x => x.Id);
        var classMap = (await classes.GetListAsync()).ToDictionary(x => x.Id);
        var hierarchyRows = await hierarchies.GetListAsync();
        var hierarchyMap = hierarchyRows.ToDictionary(x => x.Id);
        var conversionMap = (await conversions.GetListAsync(x => productIds.Contains(x.ProductId))).ToLookup(x => x.ProductId);
        return products.Select(x =>
        {
            var detail = conversionMap[x.Id].OrderBy(y => unitMap.GetValueOrDefault(y.UomId)?.Code).Select(y =>
            {
                var unit = unitMap.GetValueOrDefault(y.UomId);
                return new ProductUomDto(y.Id, y.UomId, unit?.Code ?? "", unit?.Name ?? "", y.ConversionRate, y.UomId == x.BaseUomId);
            }).ToList();
            return new ProductDto(x.Id, x.Code, x.Name, x.ProductClassId, classMap.GetValueOrDefault(x.ProductClassId)?.Name ?? "",
                x.ProductHierarchyId, HierarchyPath(x.ProductHierarchyId, hierarchyMap), x.BaseUomId,
                unitMap.GetValueOrDefault(x.BaseUomId)?.Name ?? "", x.SalesUomId,
                x.SalesUomId is { } sales ? unitMap.GetValueOrDefault(sales)?.Name : null, x.PurchaseUomId,
                x.PurchaseUomId is { } purchase ? unitMap.GetValueOrDefault(purchase)?.Name : null,
                x.SalesPrice, x.IsActive, detail);
        }).ToList();
    }

    private async Task SaveAsync(Product item, SaveProductDto input, bool isNew)
    {
        var (code, name) = Normalize(input.Code, input.Name);
        if (!isNew)
            code = item.Code;
        await EnsureCodeFreeAsync<Product>(x => x.Id != item.Id && x.Code.ToUpper() == code, code);
        if (!await Repository<ProductClass>().AnyAsync(x => x.Id == input.ProductClassId))
            throw new EntityNotFoundException(typeof(ProductClass), input.ProductClassId);
        if (input.ProductHierarchyId is not { } hierarchyId || !await Repository<ProductHierarchy>().AnyAsync(x => x.Id == hierarchyId))
            throw new BusinessException(CatalogErrorCodes.ProductHierarchyRequired);
        if (!isNew && input.BaseUomId != item.BaseUomId)
            throw new BusinessException(CatalogErrorCodes.ProductBaseUomLocked);
        var baseUomId = isNew ? input.BaseUomId : item.BaseUomId;
        if (!await Repository<UnitOfMeasure>().AnyAsync(x => x.Id == baseUomId))
            throw new EntityNotFoundException(typeof(UnitOfMeasure), baseUomId);
        if (input.SalesPrice < 0)
            throw new BusinessException(CatalogErrorCodes.ProductPriceInvalid);
        item.Code = code;
        item.Name = name;
        item.ProductClassId = input.ProductClassId;
        item.ProductHierarchyId = hierarchyId;
        item.BaseUomId = baseUomId;
        item.SalesUomId = input.SalesUomId ?? baseUomId;
        item.PurchaseUomId = input.PurchaseUomId ?? baseUomId;
        item.SalesPrice = input.SalesPrice;
        item.IsActive = input.IsActive;
    }

    private async Task SaveConversionsAsync(Product item, SaveProductDto input)
    {
        var units = (await Repository<UnitOfMeasure>().GetListAsync()).ToDictionary(x => x.Id);
        var desired = input.Uoms.GroupBy(x => x.UomId).ToDictionary(x => x.Key, x => x.Last().ConversionRate);
        if (desired.Count != input.Uoms.Count || desired.Any(x => !units.ContainsKey(x.Key) || x.Value <= 0 || decimal.Round(x.Value, 4) != x.Value))
            throw new BusinessException(CatalogErrorCodes.ConversionRate);
        desired[item.BaseUomId] = 1;
        var sales = item.SalesUomId!.Value;
        var purchase = item.PurchaseUomId!.Value;
        if (!desired.ContainsKey(sales))
            throw Missing(units.GetValueOrDefault(sales)?.Name ?? "", units[item.BaseUomId].Name);
        if (!desired.ContainsKey(purchase))
            throw Missing(units.GetValueOrDefault(purchase)?.Name ?? "", units[item.BaseUomId].Name);

        var current = await Repository<ProductUom>().GetListAsync(x => x.ProductId == item.Id);
        foreach (var row in current.Where(x => !desired.ContainsKey(x.UomId)))
        {
            EnsureUnused(units.GetValueOrDefault(row.UomId)?.Name ?? "",
                (await Repository<SalesOrderLine>().CountAsync(x => x.ProductId == item.Id && x.UomId == row.UomId), "CatalogUI:UsageOrders"),
                (await Repository<PromotionFreeItem>().CountAsync(x => x.ProductId == item.Id && x.UomId == row.UomId), "CatalogUI:UsageGifts"),
                (await Repository<PromotionProduct>().CountAsync(x => x.ProductId == item.Id && x.UomId == row.UomId), "CatalogUI:UsagePrograms"),
                (await Repository<PromotionProductBundle>().CountAsync(x => x.ProductId == item.Id && x.UomId == row.UomId), "CatalogUI:UsagePrograms"));
            await Repository<ProductUom>().DeleteAsync(row, autoSave: true);
        }
        foreach (var (uomId, rate) in desired)
        {
            var row = current.FirstOrDefault(x => x.UomId == uomId);
            if (row is null)
                await Repository<ProductUom>().InsertAsync(new ProductUom(GuidGenerator.Create()) { ProductId = item.Id, UomId = uomId, ConversionRate = rate }, autoSave: true);
            else if (row.ConversionRate != rate)
            {
                if (uomId == item.BaseUomId)
                    throw new BusinessException(CatalogErrorCodes.ConversionBase);
                row.ConversionRate = rate;
                await Repository<ProductUom>().UpdateAsync(row, autoSave: true);
            }
        }
    }

    private static BusinessException Missing(string from, string to) => new BusinessException(CatalogErrorCodes.ConversionMissing)
        .WithData("From", from).WithData("To", to);

    private static string? HierarchyPath(Guid? id, IReadOnlyDictionary<Guid, ProductHierarchy> rows)
    {
        if (id is not { } current || !rows.TryGetValue(current, out var row)) return null;
        var names = new Stack<string>();
        while (true)
        {
            names.Push(row.Name);
            if (row.ParentId is not { } parent || !rows.TryGetValue(parent, out row)) break;
        }
        return string.Join(" › ", names);
    }
}
