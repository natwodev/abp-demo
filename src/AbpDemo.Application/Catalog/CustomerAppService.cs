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
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.Customers.Default)]
public class CustomerAppService : CatalogAppService, ICustomerAppService
{
    private const int MaxAddressLength = 512;

    public virtual async Task<PagedResultDto<CustomerDto>> GetListAsync(CatalogListInput input)
    {
        var query = await Repository<Customer>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(count, await MapAsync(rows));
    }

    public virtual async Task<CustomerLookupsDto> GetLookupsAsync() => new(
        (await Repository<Company>().GetListAsync()).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList(),
        (await Repository<SalesPerson>().GetListAsync()).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.CompanyId)).ToList(),
        (await Repository<CustomerClass>().GetListAsync()).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList(),
        (await Repository<SalesChannel>().GetListAsync()).OrderBy(x => x.Code)
            .Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, x.ParentId)).ToList(),
        (await Repository<Territory>().GetListAsync()).OrderBy(x => x.Code).Select(Lookup).ToList());

    [Authorize(AbpDemoPermissions.Customers.Create)]
    [UnitOfWork(true)]
    public virtual async Task<CustomerDto> CreateAsync(SaveCustomerDto input)
    {
        var item = new Customer(GuidGenerator.Create());
        await SaveAsync(item, input, () => Repository<Customer>().InsertAsync(item, autoSave: true));
        return (await MapAsync([item]))[0];
    }

    [Authorize(AbpDemoPermissions.Customers.Update)]
    [UnitOfWork(true)]
    public virtual async Task<CustomerDto> UpdateAsync(Guid id, SaveCustomerDto input)
    {
        var item = await Repository<Customer>().GetAsync(id);
        await SaveAsync(item, input, () => Repository<Customer>().UpdateAsync(item, autoSave: true));
        return (await MapAsync([item]))[0];
    }

    [Authorize(AbpDemoPermissions.Customers.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<Customer>().GetAsync(id);
        var (programs, presets) = await CountRuleUsageAsync("CUSTOMER", id, item.Code);
        EnsureUnused(item.Name,
            (await Repository<SalesOrder>().CountAsync(x => x.CustomerId == id), "CatalogUI:UsageOrders"),
            (programs, "CatalogUI:UsagePrograms"),
            (presets, "CatalogUI:UsagePresets"));
        // Việc xếp khách vào nhóm là thuộc tính của khách, xoá cùng khách.
        await Repository<CustomerGroupItem>().DeleteAsync(x => x.CustomerId == id, autoSave: true);
        await Repository<Customer>().DeleteAsync(item, autoSave: true);
    }

    // Hai người cùng lưu một mã thì cả hai đều qua bước kiểm tra trùng; chỉ mục duy nhất chặn người sau bằng lỗi
    // cơ sở dữ liệu thô. Kiểm lại mã để báo «mã đã có».
    private Task SaveAsync(Customer item, SaveCustomerDto input, Func<Task> store) =>
        ReportingConflictAsync(async () =>
        {
            await ApplyAsync(item, input);
            await store();
        }, () => EnsureCodeFreeAsync(item.Id, item.Code));

    private Task EnsureCodeFreeAsync(Guid id, string code) =>
        EnsureCodeFreeAsync<Customer>(x => x.Id != id && x.Code.ToUpper() == code, code);

    private async Task ApplyAsync(Customer item, SaveCustomerDto input)
    {
        var (code, name) = Normalize(input.Code, input.Name);
        await EnsureCodeFreeAsync(item.Id, code);

        var address = input.Address?.Trim();
        if (address?.Length > MaxAddressLength ||
            !await Repository<Company>().AnyAsync(x => x.Id == input.CompanyId) ||
            !await Repository<CustomerClass>().AnyAsync(x => x.Id == input.CustomerClassId) ||
            !await Repository<SalesChannel>().AnyAsync(x => x.Id == input.SalesChannelId) ||
            !await Repository<Territory>().AnyAsync(x => x.Id == input.TerritoryId))
            throw new BusinessException(CatalogErrorCodes.CustomerFields);
        if (input.SalesPersonId is { } person &&
            !await Repository<SalesPerson>().AnyAsync(x => x.Id == person && x.CompanyId == input.CompanyId))
            throw new BusinessException(CatalogErrorCodes.CustomerSalesPerson);

        item.Code = code;
        item.Name = name;
        item.CompanyId = input.CompanyId;
        item.CustomerClassId = input.CustomerClassId;
        item.SalesChannelId = input.SalesChannelId;
        item.TerritoryId = input.TerritoryId;
        item.SalesPersonId = input.SalesPersonId;
        item.Address = string.IsNullOrEmpty(address) ? null : address;
    }

    private async Task<List<CustomerDto>> MapAsync(IReadOnlyList<Customer> rows)
    {
        var companies = (await Repository<Company>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        var classes = (await Repository<CustomerClass>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        var channels = (await Repository<SalesChannel>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        var territories = (await Repository<Territory>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        var people = (await Repository<SalesPerson>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        return rows.Select(x => new CustomerDto(x.Id, x.Code, x.Name, x.CompanyId, companies.GetValueOrDefault(x.CompanyId, ""),
            x.CustomerClassId, classes.GetValueOrDefault(x.CustomerClassId, ""),
            x.SalesChannelId, channels.GetValueOrDefault(x.SalesChannelId, ""),
            x.TerritoryId, territories.GetValueOrDefault(x.TerritoryId, ""),
            x.SalesPersonId, x.SalesPersonId is { } person ? people.GetValueOrDefault(person) : null, x.Address)).ToList();
    }
}
