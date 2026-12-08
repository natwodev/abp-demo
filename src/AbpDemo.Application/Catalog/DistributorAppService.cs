using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.Distributors.Default)]
public class DistributorAppService : CatalogAppService, IDistributorAppService
{
    public virtual async Task<PagedResultDto<DistributorDto>> GetListAsync(CatalogListInput input)
    {
        var query = await Repository<Company>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        var territories = await TerritoryNamesAsync();
        return new(count, rows.Select(x => Map(x, territories)).ToList());
    }

    public virtual async Task<IReadOnlyList<PromotionLookupDto>> GetTerritoriesAsync() =>
        (await Repository<Territory>().GetListAsync()).OrderBy(x => x.Code).Select(Lookup).ToList();

    [Authorize(AbpDemoPermissions.Distributors.Create)]
    [UnitOfWork(true)]
    public virtual async Task<DistributorDto> CreateAsync(SaveDistributorDto input)
    {
        var item = new Company(GuidGenerator.Create());
        await SaveAsync(item, input, () => Repository<Company>().InsertAsync(item, autoSave: true));
        return Map(item, await TerritoryNamesAsync());
    }

    [Authorize(AbpDemoPermissions.Distributors.Update)]
    [UnitOfWork(true)]
    public virtual async Task<DistributorDto> UpdateAsync(Guid id, SaveDistributorDto input)
    {
        var item = await Repository<Company>().GetAsync(id);
        await SaveAsync(item, input, () => Repository<Company>().UpdateAsync(item, autoSave: true));
        return Map(item, await TerritoryNamesAsync());
    }

    [Authorize(AbpDemoPermissions.Distributors.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<Company>().GetAsync(id);
        var (programs, presets) = await CountRuleUsageAsync("COMPANY", id, item.Code);
        EnsureUnused(item.Name,
            (await Repository<Customer>().CountAsync(x => x.CompanyId == id), "CatalogUI:UsageCustomers"),
            (await Repository<SalesPerson>().CountAsync(x => x.CompanyId == id), "CatalogUI:UsageSalesPeople"),
            (await Repository<Warehouse>().CountAsync(x => x.CompanyId == id), "CatalogUI:UsageWarehouses"),
            (await Repository<SalesOrder>().CountAsync(x => x.CompanyId == id), "CatalogUI:UsageOrders"),
            (await Repository<PromotionBudgetAllocation>().CountAsync(x => x.CompanyId == id), "CatalogUI:UsageAllocations"),
            (programs, "CatalogUI:UsagePrograms"),
            (presets, "CatalogUI:UsagePresets"));
        await Repository<Company>().DeleteAsync(item, autoSave: true);
    }

    // Hai người cùng lưu một mã thì cả hai đều qua bước kiểm tra trùng; chỉ mục duy nhất chặn người sau bằng lỗi
    // cơ sở dữ liệu thô. Kiểm lại mã để báo «mã đã có».
    private Task SaveAsync(Company item, SaveDistributorDto input, Func<Task> store) =>
        ReportingConflictAsync(async () =>
        {
            await ApplyAsync(item, input);
            await store();
        }, () => EnsureCodeFreeAsync(item.Id, item.Code));

    private Task EnsureCodeFreeAsync(Guid id, string code) =>
        EnsureCodeFreeAsync<Company>(x => x.Id != id && x.Code.ToUpper() == code, code);

    private async Task ApplyAsync(Company item, SaveDistributorDto input)
    {
        var (code, name) = Normalize(input.Code, input.Name);
        await EnsureCodeFreeAsync(item.Id, code);
        if (input.TerritoryId is { } territory && !await Repository<Territory>().AnyAsync(x => x.Id == territory))
            throw new EntityNotFoundException(typeof(Territory), territory);
        item.Code = code;
        item.Name = name;
        item.TerritoryId = input.TerritoryId;
    }

    private async Task<Dictionary<Guid, string>> TerritoryNamesAsync() =>
        (await Repository<Territory>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);

    private static DistributorDto Map(Company x, IReadOnlyDictionary<Guid, string> territories) =>
        new(x.Id, x.Code, x.Name, x.TerritoryId, x.TerritoryId is { } id ? territories.GetValueOrDefault(id) : null);
}
