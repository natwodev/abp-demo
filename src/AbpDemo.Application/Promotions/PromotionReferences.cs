using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;

namespace AbpDemo.Promotions;

internal sealed record PromotionReference(Guid? Id, string Code, string Name);

internal sealed class PromotionReferences : IPromotionReferenceNames
{
    private readonly Dictionary<string, ReferenceKind> groups = new();
    public IEnumerable<EngineProduct> Products { get; set; } = [];

    public void Set(string kind, IEnumerable<PromotionReference> rows) => groups[kind] = new(rows);
    public IEnumerable<PromotionReference> Rows(string kind) =>
        groups.TryGetValue(kind, out var rows) ? rows.ByCode.Values.OrderBy(x => x.Code) : [];
    public PromotionReference? Find(string kind, string code) =>
        groups.GetValueOrDefault(kind)?.ByCode.GetValueOrDefault(code);
    public PromotionReference? Find(string kind, Guid id) =>
        groups.GetValueOrDefault(kind)?.ById.GetValueOrDefault(id);
    public string? Name(string kind, string code) => Find(kind, code)?.Name;
    public string? Name(string kind, Guid id) => Find(kind, id)?.Name;

    private sealed class ReferenceKind(IEnumerable<PromotionReference> rows)
    {
        private readonly List<PromotionReference> items = rows.ToList();
        public Dictionary<string, PromotionReference> ByCode => byCode ??= items.ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        public Dictionary<Guid, PromotionReference> ById => byId ??= items.Where(x => x.Id.HasValue).ToDictionary(x => x.Id!.Value);
        private Dictionary<string, PromotionReference>? byCode;
        private Dictionary<Guid, PromotionReference>? byId;
    }
}

public class PromotionReferenceLoader(IPromotionLookupAppService lookups, IAbpLazyServiceProvider services) : ITransientDependency
{
    internal async Task<PromotionReferences> LoadAsync(bool includeRules, bool includePrograms = true)
    {
        var refs = new PromotionReferences();
        refs.Set("PRODUCT", await Read<Product>(x => new(x.Id, x.Code, x.Name)));
        refs.Set("UOM", await Read<UnitOfMeasure>(x => new(x.Id, x.Code, x.Name)));
        refs.Set("COMPANY", await Read<Company>(x => new(x.Id, x.Code, x.Name)));
        refs.Set("SALESPERSON", await Read<SalesPerson>(x => new(x.Id, x.Code, x.Name)));
        if (!includeRules)
            return refs;

        refs.Products = (await services.LazyGetRequiredService<PromotionCatalog>().GetProductsAsync()).Values;
        foreach (var dimension in PromotionRules.Dimensions.Where(x => x.Code != "PRODUCT"))
        {
            var rows = await lookups.GetDimensionValuesAsync(dimension.Code);
            refs.Set(dimension.Code, rows.Select(x => new PromotionReference(x.Id, x.Code, x.Name)));
        }
        refs.Set("WAREHOUSE", await Read<Warehouse>(x => new(x.Id, x.Code, x.Name)));
        refs.Set("BUDGET", await Read<PromotionBudget>(x => new(x.Id, x.Code, x.Description)));
        if (includePrograms)
            refs.Set("PROMOTION", await Read<PromotionProgram>(x => new(x.Id, x.Code, x.Description)));
        return refs;
    }

    private async Task<IEnumerable<PromotionReference>> Read<T>(Func<T, PromotionReference> map) where T : class, IEntity<Guid> =>
        (await services.LazyGetRequiredService<IRepository<T, Guid>>().GetListAsync()).Select(map);
}
