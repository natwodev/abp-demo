using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Catalog;

[Authorize(AbpDemoPermissions.OrderTypes.Default)]
public class OrderTypeAppService : CatalogAppService, IOrderTypeAppService
{
    public virtual async Task<PagedResultDto<OrderTypeDto>> GetListAsync(CatalogListInput input)
    {
        var query = await Repository<OrderType>().GetQueryableAsync();
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.ToUpper().Contains(search) || x.Name.ToUpper().Contains(search));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var rows = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Skip(input.SkipCount).Take(input.MaxResultCount));
        return new(count, rows.Select(Map).ToList());
    }

    [Authorize(AbpDemoPermissions.OrderTypes.Create)]
    [UnitOfWork(true)]
    public virtual async Task<OrderTypeDto> CreateAsync(SaveOrderTypeDto input)
    {
        var item = new OrderType(GuidGenerator.Create());
        await ApplyAsync(item, input);
        await Repository<OrderType>().InsertAsync(item, autoSave: true);
        return Map(item);
    }

    [Authorize(AbpDemoPermissions.OrderTypes.Update)]
    [UnitOfWork(true)]
    public virtual async Task<OrderTypeDto> UpdateAsync(Guid id, SaveOrderTypeDto input)
    {
        var item = await Repository<OrderType>().GetAsync(id);
        await ApplyAsync(item, input);
        await Repository<OrderType>().UpdateAsync(item, autoSave: true);
        return Map(item);
    }

    [Authorize(AbpDemoPermissions.OrderTypes.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id)
    {
        var item = await Repository<OrderType>().GetAsync(id);
        if (item.IsDefault)
            throw new BusinessException(CatalogErrorCodes.DefaultTypeDelete);
        EnsureUnused(item.Name,
            (await Repository<SalesOrder>().CountAsync(x => x.OrderTypeId == id), "CatalogUI:UsageOrders"));
        await Repository<OrderType>().DeleteAsync(item, autoSave: true);
    }

    // Trong số loại đang dùng luôn có đúng một loại mặc định.
    private async Task ApplyAsync(OrderType item, SaveOrderTypeDto input)
    {
        var (code, name) = Normalize(input.Code, input.Name, OrderType.MaxNameLength);
        var id = item.Id;
        await EnsureCodeFreeAsync<OrderType>(x => x.Id != id && x.Code.ToUpper() == code, code);

        var current = await Repository<OrderType>().FindAsync(x => x.IsDefault);
        // Chưa có loại mặc định thì loại đang dùng đầu tiên được lưu sẽ nhận vai trò này.
        var isDefault = input.IsDefault || (current is null && input.IsActive);
        if (!input.IsActive && (isDefault || current?.Id == id))
            throw new BusinessException(CatalogErrorCodes.DefaultTypeInactive);
        if (current?.Id == id && !isDefault)
            throw new BusinessException(CatalogErrorCodes.DefaultTypeRequired);
        if (isDefault && current is not null && current.Id != id)
        {
            current.IsDefault = false;
            // Lưu trước để chỉ mục «một mặc định» không bị vi phạm giữa chừng.
            await Repository<OrderType>().UpdateAsync(current, autoSave: true);
        }

        item.Code = code;
        item.Name = name;
        item.ApplyPromotion = input.ApplyPromotion;
        item.IsActive = input.IsActive;
        item.IsDefault = isDefault;
    }

    private static OrderTypeDto Map(OrderType x) => new(x.Id, x.Code, x.Name, x.ApplyPromotion, x.IsDefault, x.IsActive);
}
