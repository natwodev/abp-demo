using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.UnitsOfMeasure.Default)]
public class UnitOfMeasureAppService : CatalogAppService, IUnitOfMeasureAppService
{
    public virtual async Task<PagedResultDto<UnitOfMeasureDto>> GetListAsync(CatalogListInput input)
    {
        var query = await Repository<UnitOfMeasure>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(count, rows.Select(Map).ToList());
    }

    [Authorize(AbpDemoPermissions.UnitsOfMeasure.Create)]
    [UnitOfWork(true)]
    public virtual async Task<UnitOfMeasureDto> CreateAsync(SaveUnitOfMeasureDto input)
    {
        var item = new UnitOfMeasure(GuidGenerator.Create());
        await ApplyAsync(item, input, allowCodeChange: true);
        await Repository<UnitOfMeasure>().InsertAsync(item, autoSave: true);
        return Map(item);
    }

    [Authorize(AbpDemoPermissions.UnitsOfMeasure.Update)]
    [UnitOfWork(true)]
    public virtual async Task<UnitOfMeasureDto> UpdateAsync(Guid id, SaveUnitOfMeasureDto input)
    {
        var item = await Repository<UnitOfMeasure>().GetAsync(id);
        await ApplyAsync(item, input, allowCodeChange: false);
        await Repository<UnitOfMeasure>().UpdateAsync(item, autoSave: true);
        return Map(item);
    }

    [Authorize(AbpDemoPermissions.UnitsOfMeasure.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<UnitOfMeasure>().GetAsync(id);
        var (programs, presets) = await CountUomUsageAsync(item.Code);
        EnsureUnused(item.Name,
            (await Repository<Product>().CountAsync(x => x.BaseUomId == id || x.SalesUomId == id || x.PurchaseUomId == id), "CatalogUI:UsageProducts"),
            (await Repository<ProductUom>().CountAsync(x => x.UomId == id), "CatalogUI:UsageConversions"),
            (await Repository<SalesOrderLine>().CountAsync(x => x.UomId == id), "CatalogUI:UsageOrders"),
            (await Repository<PromotionFreeItem>().CountAsync(x => x.UomId == id), "CatalogUI:UsageGifts"),
            (await Repository<PromotionProduct>().CountAsync(x => x.UomId == id), "CatalogUI:UsagePrograms"),
            (await Repository<PromotionProductBundle>().CountAsync(x => x.UomId == id), "CatalogUI:UsagePrograms"),
            (programs, "CatalogUI:UsagePrograms"), (presets, "CatalogUI:UsagePresets"));
        await Repository<UnitOfMeasure>().DeleteAsync(item, autoSave: true);
    }

    private async Task ApplyAsync(UnitOfMeasure item, SaveUnitOfMeasureDto input, bool allowCodeChange)
    {
        var (code, name) = Normalize(input.Code, input.Name);
        if (!allowCodeChange)
            code = item.Code;
        await EnsureCodeFreeAsync<UnitOfMeasure>(x => x.Id != item.Id && x.Code.ToUpper() == code, code);
        item.Code = code;
        item.Name = name;
    }

    private async Task<(int Programs, int Presets)> CountUomUsageAsync(string code)
    {
        var programs = await Repository<PromotionProgram>().GetListAsync();
        var presets = await Repository<PromotionPredicatePreset>().GetListAsync();
        return (programs.Count(x => HasUom(x.RuleTreeJson)), presets.Count(x => HasUom(x.RuleTreeJson)));

        bool HasUom(string json)
        {
            try { return Visit(JsonSerializer.Deserialize<RuleTree>(json, PromotionRules.Json)?.Root); }
            catch (JsonException) { return false; }
        }
        bool Visit(RuleNode? node) => node is not null &&
            (string.Equals(node.UomCode, code, StringComparison.OrdinalIgnoreCase) || node.Children?.Any(Visit) == true);
    }

    private static UnitOfMeasureDto Map(UnitOfMeasure x) => new(x.Id, x.Code, x.Name);
}
