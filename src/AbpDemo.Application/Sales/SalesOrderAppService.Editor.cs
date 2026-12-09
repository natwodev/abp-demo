using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Numbering;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Data;
using Volo.Abp.Uow;

namespace AbpDemo.Sales;

public partial class SalesOrderAppService
{
    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    public virtual async Task<SalesOrderEditorLookupsDto> GetEditorLookupsAsync()
    {
        var customers = await Repository<Customer>().GetListAsync();
        var products = await Repository<Product>().GetListAsync(x => x.IsActive);
        var channels = await Repository<PromotionChannel>().GetListAsync();
        var units = (await Repository<UnitOfMeasure>().GetListAsync()).ToDictionary(x => x.Id);
        var conversions = (await Repository<ProductUom>().GetListAsync()).ToLookup(x => x.ProductId);
        var types = await Repository<OrderType>().GetListAsync();
        var companies = await Repository<Company>().GetListAsync();
        // ParentId của khách hàng là nhà phân phối, để màn đơn chỉ hiện khách của nhà phân phối đã chọn.
        return new(customers.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, ParentId: x.CompanyId)).ToList(),
            products.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name, Price: x.SalesPrice,
                BaseUomId: x.BaseUomId)).ToList(),
            channels.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList(),
            products.ToDictionary(x => x.Id, product => (IReadOnlyList<PromotionLookupDto>)conversions[product.Id]
                .Where(x => x.ConversionRate > 0).Select(x => units.TryGetValue(x.UomId, out var unit)
                    ? new PromotionLookupDto(unit.Id, unit.Code, unit.Name, ConversionRate: x.ConversionRate) : null)
                .OfType<PromotionLookupDto>().OrderBy(x => x.Code).ToList()))
        {
            OrderTypes = types.OrderBy(x => x.Code)
                .Select(x => new SalesOrderTypeDto(x.Id, x.Code, x.Name, x.ApplyPromotion, x.IsDefault, x.IsActive)).ToList(),
            Companies = companies.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList()
        };
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    public virtual async Task<SalesOrderCustomerDto> GetEditorCustomerAsync(Guid customerId)
    {
        var customer = await Repository<Customer>().GetAsync(customerId);
        var company = await Repository<Company>().GetAsync(customer.CompanyId);
        var salesPerson = customer.SalesPersonId is { } id ? await Repository<SalesPerson>().FindAsync(id) : null;
        var customerClass = await Repository<CustomerClass>().GetAsync(customer.CustomerClassId);
        var channel = await Repository<SalesChannel>().GetAsync(customer.SalesChannelId);
        var territory = await Repository<Territory>().GetAsync(customer.TerritoryId);
        var warehouses = (await Repository<Warehouse>().GetListAsync(x => x.CompanyId == customer.CompanyId))
            .Select(x => x.Id).ToArray();
        var locations = await Repository<WarehouseLocation>().GetListAsync(x => warehouses.Contains(x.WarehouseId));
        var stock = await Repository<ProductWarehouse>().GetListAsync(x => warehouses.Contains(x.WarehouseId));
        return new(customer.Name, company.Name, salesPerson?.Name, customerClass.Name, channel.Name, territory.Name,
            customer.Address, locations.OrderBy(x => x.Code).Select(x => new PromotionLookupDto(x.Id, x.Code, x.Name)).ToList(),
            stock.GroupBy(x => x.ProductId).ToDictionary(x => x.Key, x => x.Sum(y => Math.Max(0, y.QuantityOnHand))));
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    public virtual async Task<SalesOrderPreviewDto> PreviewAsync(SalesOrderPreviewInput input)
    {
        var context = await LoadEditorAsync(input);
        var result = Calculate(context);
        return await BuildPreviewAsync(context, result, input.Order);
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Create)]
    public virtual async Task<SalesOrderDetailDto> SaveDraftAsync(Guid id, SalesOrderWriteInput input)
    {
        using var operation = BeginOrderWrite();
        // Đơn chưa lưu lần nào không có tem phiên bản; chỉ nó mới cần cấp số.
        if (input.ConcurrencyStamp is null)
            await numbering.LockAsync();
        var existing = await LoadWritableDraftAsync(id, input.ConcurrencyStamp);
        var context = await LoadEditorAsync(input.Preview);
        // Đơn nháp đã mang loại này từ trước vẫn lưu được; chỉ chặn khi lập mới hoặc đổi sang loại đã ngừng dùng.
        if (existing is null || existing.OrderTypeId != context.OrderType?.Id)
            EnsureTypeActive(context.OrderType);
        var result = Calculate(context);
        var number = existing is null
            ? await IssueOrderNoAsync(context.OrderType, context.Customer.CompanyId, input.Preview.Order.OrderDate) : null;
        var order = existing ?? new SalesOrder(id) { OrderNo = number!.Text };
        await StoreDraftAsync(order, existing is null, input.Preview.Order, context, result, operation);
        await operation.SaveChangesAsync();
        var detail = WithWarning(await DetailAsync(order), number);
        await operation.CompleteAsync();
        return detail;
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Confirm)]
    public virtual Task<SalesOrderConfirmationDto> ConfirmOrderAsync(Guid id, SalesOrderWriteInput input) =>
        // Người khác ghi chen lúc đang xác nhận (sửa ngân sách, xác nhận đơn dùng chung quỹ hay quà) thì cơ sở dữ liệu huỷ
        // giao dịch: đơn vẫn là nháp, chưa trừ gì. Trả kết quả tính lại theo dữ liệu mới để người dùng xem rồi xác nhận lại.
        ReportingConflictAsync(() => ConfirmDraftAsync(id, input),
            async failure => IsWriteConflict(failure) ? await ConfirmDraftAsync(id, input, reviewOnly: true) : null);

    private async Task<SalesOrderConfirmationDto> ConfirmDraftAsync(Guid id, SalesOrderWriteInput input, bool reviewOnly = false)
    {
        using var operation = BeginOrderWrite();
        if (input.ConcurrencyStamp is null && !reviewOnly)
            await numbering.LockAsync();
        var existing = await Repository<SalesOrder>().FindAsync(id);
        if (existing?.Status == SalesOrderStatus.Confirmed)
        {
            var alreadyConfirmed = await DetailAsync(existing);
            await operation.CompleteAsync();
            return new(alreadyConfirmed, null);
        }
        CheckDraftVersion(id, existing, input.ConcurrencyStamp);
        var orderInput = input.Preview.Order;
        if (existing is null)
            await AuthorizationService.CheckAsync(AbpDemoPermissions.SalesOrders.Create);
        else if (!await AuthorizationService.IsGrantedAsync(AbpDemoPermissions.SalesOrders.Create))
            orderInput = ToOrderInput(existing, await GetPaidLinesAsync(id));

        var context = await LoadEditorAsync(new() { Order = orderInput, GiftSelections = input.Preview.GiftSelections });
        EnsureTypeActive(context.OrderType);
        var result = Calculate(context);
        // Engine lỗi thì không còn nhóm quà để đối chiếu. Người dùng phải đọc cảnh báo ở lần bấm đầu rồi bấm lần hai
        // mới được xác nhận đơn không khuyến mãi, kể cả khi màn hình đã hiện sẵn kết quả lỗi đó.
        if (reviewOnly || result.GiftGroups.Any(x => x.Pending) || (!result.CalculationFailed && !SelectionsMatch(context.Order, result)) ||
            input.ReviewToken != ReviewToken(orderInput, context, result, confirming: true))
        {
            var review = await BuildPreviewAsync(context, result, orderInput, confirming: true);
            await operation.CompleteAsync();
            return new(null, review);
        }

        var number = existing is null
            ? await IssueOrderNoAsync(context.OrderType, context.Customer.CompanyId, orderInput.OrderDate) : null;
        var order = existing ?? new SalesOrder(id) { OrderNo = number!.Text };
        result = await ExplainAsync(result, context.Resources);
        SetHeader(order, orderInput, context, result, SalesOrderStatus.Confirmed);
        order.GiftSelectionsJson = null;
        if (existing is not null)
            await ReplaceDraftLinesAsync(order.Id, operation);
        await StoreHeaderAsync(order, existing is null);
        await PersistConfirmationAsync(order.Id, context, result);
        await operation.SaveChangesAsync();
        var detail = WithWarning(await DetailAsync(order), number);
        await operation.CompleteAsync();
        return new(detail, null);
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Create)]
    public virtual async Task DeleteDraftAsync(Guid id, string concurrencyStamp)
    {
        using var operation = BeginOrderWrite();
        var draft = await Repository<SalesOrder>().FindAsync(id);
        if (draft is not null)
        {
            CheckDraftVersion(id, draft, concurrencyStamp);
            await Repository<SalesOrder>().DeleteAsync(draft);
        }
        await operation.CompleteAsync();
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Create)]
    public virtual async Task<SalesOrderDetailDto> DuplicateAsync(Guid id, Guid draftId)
    {
        using var operation = BeginOrderWrite();
        if (id == draftId || draftId == Guid.Empty)
            throw new BusinessException(PromotionErrorCodes.OrderChanged);
        await numbering.LockAsync();
        var saved = await Repository<SalesOrder>().FindAsync(draftId);
        IssuedNumber? number = null;
        if (saved is null)
        {
            var source = await Repository<SalesOrder>().GetAsync(id);
            var lines = await GetPaidLinesAsync(id);
            var type = source.OrderTypeId is { } typeId ? await Repository<OrderType>().FindAsync(typeId) : null;
            if (type is not { IsActive: true })
                type = await DefaultTypeAsync();
            var customer = await Repository<Customer>().GetAsync(source.CustomerId);
            var moved = customer.CompanyId != source.CompanyId;
            // Bản sao là đơn mới nên nhận số mới.
            number = await IssueOrderNoAsync(type, customer.CompanyId, source.OrderDate);
            // Copy the paid lines even when an item's catalogue entry is now inactive.
            saved = new(draftId)
            {
                OrderNo = number.Text, CustomerId = source.CustomerId, OrderDate = source.OrderDate,
                OrderTime = source.OrderTime, PromotionChannelId = source.PromotionChannelId, OrderTypeId = type?.Id,
                // Khách đã chuyển nhà phân phối thì bản nháp mới theo nhà phân phối hiện tại, bỏ vị trí kho cũ.
                CompanyId = customer.CompanyId, SalesPersonId = moved ? customer.SalesPersonId : source.SalesPersonId,
                WarehouseLocationId = moved ? null : source.WarehouseLocationId, Note = source.Note,
                SubTotal = source.SubTotal, NetTotal = source.SubTotal, Status = SalesOrderStatus.Draft
            };
            await Repository<SalesOrder>().InsertAsync(saved);
            await Repository<SalesOrderLine>().InsertManyAsync(lines.Select(x => new SalesOrderLine(GuidGenerator.Create())
            {
                SalesOrderId = draftId, Idx = x.Idx, ProductId = x.ProductId, UomId = x.UomId,
                Quantity = x.Quantity, UnitPrice = x.UnitPrice, Amount = x.Amount
            }));
            await operation.SaveChangesAsync();
        }
        var detail = WithWarning(await DetailAsync(saved), number);
        await operation.CompleteAsync();
        return detail;
    }

    private Task<List<SalesOrderLine>> GetPaidLinesAsync(Guid id) =>
        Repository<SalesOrderLine>().GetListAsync(x => x.SalesOrderId == id && !x.IsFreeItem);

    private static SalesOrderInput ToOrderInput(SalesOrder source, IEnumerable<SalesOrderLine> lines) => new()
    {
        CustomerId = source.CustomerId, OrderTypeId = source.OrderTypeId, CompanyId = source.CompanyId,
        OrderDate = source.OrderDate, OrderTime = source.OrderTime,
        PromotionChannelId = source.PromotionChannelId, WarehouseLocationId = source.WarehouseLocationId,
        Note = source.Note, Lines = lines.OrderBy(x => x.Idx).Select(x => new SalesOrderLineInput
        {
            ProductId = x.ProductId, UomId = x.UomId, Quantity = x.Quantity, UnitPrice = x.UnitPrice
        }).ToList()
    };

    private IUnitOfWork BeginOrderWrite() =>
        unitOfWork.Begin(requiresNew: true, isTransactional: true, isolationLevel: IsolationLevel.Serializable);

    // Cơ sở dữ liệu huỷ giao dịch vì có người ghi chen: không tuần tự hoá được (40001), khoá chết (40P01), tem phiên bản lệch.
    private static bool IsWriteConflict(Exception? exception) => exception is not null &&
        (exception is AbpDbConcurrencyException or DbException { SqlState: "40001" or "40P01" } ||
         IsWriteConflict(exception.InnerException));

    private async Task<SalesOrder?> LoadWritableDraftAsync(Guid id, string? stamp)
    {
        var order = await Repository<SalesOrder>().FindAsync(id);
        CheckDraftVersion(id, order, stamp);
        return order;
    }

    private static void CheckDraftVersion(Guid id, SalesOrder? order, string? stamp)
    {
        if (id == Guid.Empty || (order is null ? stamp is not null :
            order.Status != SalesOrderStatus.Draft || stamp != order.ConcurrencyStamp))
            throw new BusinessException(PromotionErrorCodes.OrderChanged);
    }

    private async Task StoreDraftAsync(SalesOrder order, bool isNew, SalesOrderInput input,
        CalculationContext context, EngineResult result, IUnitOfWork operation)
    {
        SetHeader(order, input, context, result, SalesOrderStatus.Draft);
        order.GiftSelectionsJson = JsonSerializer.Serialize(result.GiftGroups.Where(x => !x.Pending && x.Options.Any(y => y.CanSelect))
            .Select(x => new SalesOrderGiftSelectionDto(x.Key.BreakId, x.Key.LineIdx, x.Selected)), PromotionRules.Json);
        if (!isNew)
            await ReplaceDraftLinesAsync(order.Id, operation);
        await StoreHeaderAsync(order, isNew);
        await Repository<SalesOrderLine>().InsertManyAsync(context.Order.Lines.Select(x => new SalesOrderLine(GuidGenerator.Create())
        {
            SalesOrderId = order.Id, Idx = x.Idx, ProductId = x.Product.Id, UomId = x.UomId,
            Quantity = x.Quantity, UnitPrice = x.UnitPrice, Amount = x.Amount,
            DiscountAmount = result.LineDiscounts.GetValueOrDefault(x.Idx)
        }));
    }

    private async Task ReplaceDraftLinesAsync(Guid id, IUnitOfWork operation)
    {
        await Repository<SalesOrderLine>().DeleteAsync(x => x.SalesOrderId == id);
        await operation.SaveChangesAsync();
    }

    private Task StoreHeaderAsync(SalesOrder order, bool isNew) => isNew
        ? Repository<SalesOrder>().InsertAsync(order) : Repository<SalesOrder>().UpdateAsync(order);

    private static void SetHeader(SalesOrder order, SalesOrderInput input, CalculationContext context,
        EngineResult result, SalesOrderStatus status)
    {
        order.CustomerId = context.Customer.Id;
        order.OrderTypeId = context.OrderType?.Id;
        order.OrderDate = input.OrderDate;
        order.OrderTime = input.OrderTime;
        order.PromotionChannelId = input.PromotionChannelId;
        order.CompanyId = context.Customer.CompanyId;
        order.SalesPersonId = context.Customer.SalesPersonId;
        order.WarehouseLocationId = input.WarehouseLocationId;
        order.SubTotal = result.SubTotal;
        order.DiscountTotal = result.DiscountTotal;
        order.NetTotal = result.NetTotal;
        order.Status = status;
        order.Note = input.Note?.Trim();
    }

    private static IReadOnlyList<SalesOrderGiftSelectionDto> ReadGiftSelections(SalesOrder order) =>
        order.GiftSelectionsJson is { } json
            ? JsonSerializer.Deserialize<List<SalesOrderGiftSelectionDto>>(json, PromotionRules.Json) ?? [] : [];

    private async Task<CalculationContext> LoadEditorAsync(SalesOrderPreviewInput input)
    {
        var choices = ParseGiftSelections(input.GiftSelections ?? []);
        var context = await LoadAsync(input.Order, false);
        return WithGiftSelections(context, choices);
    }

    private static Dictionary<EngineGiftKey, IReadOnlyList<Guid>>? ParseGiftSelections(
        IEnumerable<SalesOrderGiftSelectionDto?>? selections)
    {
        if (selections is null)
            return null;
        var choices = new Dictionary<EngineGiftKey, IReadOnlyList<Guid>>();
        foreach (var choice in selections)
            if (choice is null || choice.ItemIds is null || !choices.TryAdd(new(choice.BreakId, choice.LineIdx), choice.ItemIds))
                throw new BusinessException(PromotionErrorCodes.OrderGiftSelectionInvalid);
        return choices;
    }

    private static CalculationContext WithGiftSelections(CalculationContext context,
        Dictionary<EngineGiftKey, IReadOnlyList<Guid>>? choices)
    {
        if (choices is null)
            return context;
        // Đơn không tính khuyến mãi thì lựa chọn hàng tặng cũ không còn ý nghĩa.
        if (context.SkipsPromotion)
            choices.Clear();
        return context with { Order = context.Order with { GiftSelections = choices } };
    }

    private async Task<IReadOnlyList<SalesOrderGiftGroupDto>> MapGiftGroupsAsync(EngineResult result,
        IReadOnlyDictionary<Guid, string>? products = null, IReadOnlyDictionary<Guid, string>? units = null)
    {
        if (result.GiftGroups.Count == 0)
            return [];
        if (products is null)
        {
            var ids = result.GiftGroups.SelectMany(x => x.Options).Select(x => x.ProductId).Distinct().ToArray();
            products = (await Repository<Product>().GetListAsync(x => ids.Contains(x.Id))).ToDictionary(x => x.Id, x => x.Name);
        }
        units ??= (await Repository<UnitOfMeasure>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        return result.GiftGroups.Select(group => new SalesOrderGiftGroupDto(group.Key.BreakId, group.Key.LineIdx,
            group.Program, group.Tier, group.ChooseOne, group.Pending, group.Options.Select(x => new SalesOrderGiftOptionDto(x.Id,
                products.GetValueOrDefault(x.ProductId, ""), units.GetValueOrDefault(x.UomId, ""),
                x.Quantity, x.Available, x.CanSelect)).ToList(), group.Selected)).ToList();
    }

    private static bool SelectionsMatch(EngineOrder order, EngineResult result) =>
        order.GiftSelections!.All(choice => result.GiftGroups.Any(x => x.Key == choice.Key && !x.Pending &&
            x.Options.Any(option => option.CanSelect) && x.Selected.ToHashSet().SetEquals(choice.Value)));

    // Khi engine lỗi, mã của lần xem thử khác mã của lần bấm xác nhận đầu tiên; còn lại hai mã giống nhau.
    private static string ReviewToken(SalesOrderInput input, CalculationContext context, EngineResult result, bool confirming) =>
        Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            Acknowledged = confirming && result.CalculationFailed,
            input.CustomerId, input.OrderDate, input.OrderTime, input.PromotionChannelId, input.WarehouseLocationId,
            OrderTypeId = context.OrderType?.Id, context.Customer.CompanyId, context.SkipsPromotion,
            Lines = context.Order.Lines.Select(x => new { ProductId = x.Product.Id, x.UomId, x.Quantity, x.UnitPrice }),
            result.SubTotal, result.DiscountTotal, result.NetTotal, result.LineDiscounts, result.Applied, result.Rejected, result.Warnings,
            Gifts = result.GiftGroups.Select(x => new
            {
                x.Key, x.ChooseOne, x.Pending, x.Selected,
                Options = x.Options.Select(o => new { o.Id, o.Quantity, o.CanSelect })
            })
        }, PromotionRules.Json)));

    private async Task<SalesOrderPreviewDto> BuildPreviewAsync(CalculationContext context, EngineResult result, SalesOrderInput input,
        bool confirming = false)
    {
        var activeProducts = (await Repository<Product>().GetListAsync(x => x.IsActive)).ToDictionary(x => x.Id, x => x.Name);
        var suggestions = result.CalculationFailed ? [] : Suggest(context, activeProducts.Keys.ToHashSet());
        var productIds = result.GiftGroups.SelectMany(x => x.Options).Select(x => x.ProductId)
            .Concat(suggestions.SelectMany(x => x.Award.Gifts).Select(x => x.ProductId)).Distinct().ToArray();
        var productNames = (await Repository<Product>().GetListAsync(x => productIds.Contains(x.Id)))
            .ToDictionary(x => x.Id, x => x.Name);
        var units = (await Repository<UnitOfMeasure>().GetListAsync()).ToDictionary(x => x.Id, x => x.Name);
        var explained = await ExplainAsync(result, context.Resources);
        return new(await MapSimulationAsync(explained, context), ReviewToken(input, context, result, confirming),
            await MapGiftGroupsAsync(result, productNames, units),
            suggestions.Select(x => new SalesOrderSuggestionDto(x.ProgramId, x.Program, x.ProductId, x.UomId, x.LineIdx,
                activeProducts[x.ProductId], units[x.UomId], x.Quantity, x.Award.Trace is { } trace && (trace.UpperLimit <= 0 || trace.UncappedDiscount <= trace.UpperLimit)
                    ? trace.Percent : null, x.Award.Discount,
                x.Award.Gifts.GroupBy(g => (g.ProductId, g.UomId)).Select(g => new SalesOrderSuggestionGiftDto(
                    productNames[g.Key.ProductId], units[g.Key.UomId], g.Sum(y => y.Quantity))).ToList(),
                x.ChooseOne)).ToList())
        {
            CalculationFailed = result.CalculationFailed
        };
    }
}
