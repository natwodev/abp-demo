using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Numbering;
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
        var numberings = (await Repository<NumberingSequence>().GetListAsync()).ToDictionary(x => x.Id, x => x.Code);
        return new(count, rows.Select(x => Map(x, x.NumberingSequenceId is { } id ? numberings.GetValueOrDefault(id) : null)).ToList());
    }

    public virtual async Task<IReadOnlyList<NumberingOptionDto>> GetNumberingsAsync() =>
        (await Repository<NumberingSequence>().GetListAsync()).OrderBy(x => x.Code)
            .Select(x => new NumberingOptionDto(x.Id, x.Code, x.Name, x.IsActive)).ToList();

    [Authorize(AbpDemoPermissions.OrderTypes.Create)]
    [UnitOfWork(true)]
    public virtual async Task<OrderTypeDto> CreateAsync(SaveOrderTypeDto input)
    {
        var item = new OrderType(GuidGenerator.Create());
        await SaveAsync(item, input, () => Repository<OrderType>().InsertAsync(item, autoSave: true));
        return await MapAsync(item);
    }

    [Authorize(AbpDemoPermissions.OrderTypes.Update)]
    [UnitOfWork(true)]
    public virtual async Task<OrderTypeDto> UpdateAsync(Guid id, SaveOrderTypeDto input)
    {
        var item = await Repository<OrderType>().GetAsync(id);
        await SaveAsync(item, input, () => Repository<OrderType>().UpdateAsync(item, autoSave: true));
        return await MapAsync(item);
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

    // Hai người cùng lưu thì cả hai đều qua bước kiểm tra; cơ sở dữ liệu chặn người sau bằng lỗi thô (trùng mã, hoặc
    // hai loại cùng làm mặc định). Tra lại để báo người đó lý do.
    private Task SaveAsync(OrderType item, SaveOrderTypeDto input, Func<Task> store)
    {
        Guid? seenDefault = null;
        return ReportingConflictAsync(async () =>
        {
            seenDefault = await ApplyAsync(item, input);
            await store();
        }, async () =>
        {
            await EnsureCodeFreeAsync(item.Id, item.Code);
            var id = item.Id;
            // Loại mặc định giờ đã khác loại mình đọc lúc nãy: người khác vừa đổi mặc định trước mình.
            if (item.IsDefault && await Repository<OrderType>().FindAsync(x => x.IsDefault && x.Id != id) is { } winner &&
                winner.Id != seenDefault)
                throw new BusinessException(CatalogErrorCodes.DefaultTypeChanged).WithData("Name", winner.Name);
        });
    }

    private Task EnsureCodeFreeAsync(Guid id, string code) =>
        EnsureCodeFreeAsync<OrderType>(x => x.Id != id && x.Code.ToUpper() == code, code);

    // Trong số loại đang dùng luôn có đúng một loại mặc định. Trả về loại đang mặc định lúc đọc.
    private async Task<Guid?> ApplyAsync(OrderType item, SaveOrderTypeDto input)
    {
        var (code, name) = Normalize(input.Code, input.Name, OrderType.MaxNameLength);
        var id = item.Id;
        await EnsureCodeFreeAsync(id, code);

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

        // Loại đơn đang mang bộ đã tắt vẫn lưu lại được; chỉ chặn khi chọn mới một bộ đã tắt.
        if (input.NumberingSequenceId is { } numberingId && numberingId != item.NumberingSequenceId)
        {
            var numbering = await Repository<NumberingSequence>().FindAsync(numberingId)
                ?? throw new BusinessException(NumberingErrorCodes.Missing).WithData("Code", numberingId);
            if (!numbering.IsActive)
                throw new BusinessException(NumberingErrorCodes.Inactive).WithData("Name", numbering.Name);
        }
        item.NumberingSequenceId = input.NumberingSequenceId;

        item.Code = code;
        item.Name = name;
        item.ApplyPromotion = input.ApplyPromotion;
        item.IsActive = input.IsActive;
        item.IsDefault = isDefault;
        return current?.Id;
    }

    private async Task<OrderTypeDto> MapAsync(OrderType x) => Map(x, x.NumberingSequenceId is { } id
        ? (await Repository<NumberingSequence>().FindAsync(id))?.Code : null);

    private static OrderTypeDto Map(OrderType x, string? numbering) =>
        new(x.Id, x.Code, x.Name, x.ApplyPromotion, x.IsDefault, x.IsActive)
        {
            NumberingSequenceId = x.NumberingSequenceId, Numbering = numbering
        };
}
