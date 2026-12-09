using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Numbering;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Data;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Uow;

namespace AbpDemo.Sales;

public partial class SalesOrderAppService(PromotionCatalog catalog, PromotionEngine engine, IUnitOfWorkManager unitOfWork,
    NumberingManager numbering) : AbpDemoAppService, ISalesOrderAppService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    [Authorize(AbpDemoPermissions.Promotions.Simulate)]
    public virtual async Task<PromotionSimulationDto> SimulateAsync(SalesOrderInput input)
    {
        var choices = ParseGiftSelections(input.GiftSelections);
        // Màn «Thử tính khuyến mãi» không chọn loại đơn nên không áp loại mặc định.
        var context = WithGiftSelections(await LoadAsync(input, input.IncludeOpen, useDefaultType: false), choices);
        var result = await ExplainAsync(Calculate(context), context.Resources);
        var simulation = await MapSimulationAsync(result, context);
        // Lời gọi không kèm lựa chọn (API, bài kiểm cũ) giữ cách cũ: cộng mọi hàng tặng, không có nhóm quà để chọn.
        return choices is null ? simulation : simulation with { GiftGroups = await MapGiftGroupsAsync(result) };
    }

    [Authorize(AbpDemoPermissions.Promotions.Simulate)]
    [Authorize(AbpDemoPermissions.SalesOrders.Create)]
    public virtual async Task<SalesOrderDetailDto> CreateAsync(SalesOrderInput input)
    {
        using var operation = BeginOrderWrite();
        var choices = ParseGiftSelections(input.GiftSelections);
        await numbering.LockAsync();
        var context = WithGiftSelections(await LoadAsync(input, false), choices);
        EnsureTypeActive(context.OrderType);
        var calculated = Calculate(context);
        // Lưu từ màn thử tính thì quà phải là quà đã chọn; còn nhóm chưa chọn thì không lưu đơn thiếu quà.
        if (choices is not null && calculated.GiftGroups.Any(x => x.Pending))
            throw new BusinessException(PromotionErrorCodes.OrderGiftSelectionInvalid);
        var result = await ExplainAsync(calculated, context.Resources);
        var number = await IssueOrderNoAsync(context.OrderType, context.Customer.CompanyId, input.OrderDate);
        var order = new SalesOrder(GuidGenerator.Create()) { OrderNo = number.Text };
        SetHeader(order, input, context, result, SalesOrderStatus.Confirmed);
        await Repository<SalesOrder>().InsertAsync(order);
        await PersistConfirmationAsync(order.Id, context, result);
        await operation.SaveChangesAsync();
        var detail = WithWarning(await DetailAsync(order), number);
        await operation.CompleteAsync();
        return detail;
    }

    private async Task PersistConfirmationAsync(Guid id, CalculationContext context, EngineResult result)
    {
        var lines = context.Order.Lines.Select(x => new SalesOrderLine(GuidGenerator.Create())
        {
            SalesOrderId = id, Idx = x.Idx, ProductId = x.Product.Id, UomId = x.UomId,
            Quantity = x.Quantity, UnitPrice = x.UnitPrice, Amount = x.Amount,
            DiscountAmount = result.LineDiscounts.GetValueOrDefault(x.Idx)
        }).ToList();
        var regularLineIds = lines.ToDictionary(x => x.Idx, x => x.Id);
        var discounts = new List<SalesOrderDiscount>();
        foreach (var applied in result.Applied)
        {
            foreach (var award in applied.Awards)
            {
                var charge = award.Charge;
                if (award.Discount > 0)
                {
                    discounts.Add(NewDiscount(applied, award, charge));
                    charge = null;
                }
                foreach (var gift in award.Gifts)
                {
                    var line = new SalesOrderLine(GuidGenerator.Create())
                    {
                        SalesOrderId = id, Idx = lines.Count + 1, ProductId = gift.ProductId,
                        UomId = gift.UomId, Quantity = gift.Quantity, IsFreeItem = true,
                        PromotionProgramId = applied.ProgramId, WarehouseId = gift.WarehouseId,
                        WarehouseLocationId = gift.WarehouseLocationId
                    };
                    lines.Add(line);
                    discounts.Add(NewDiscount(applied, award, charge, line));
                    charge = null;
                }
            }
        }

        await Repository<SalesOrderLine>().InsertManyAsync(lines);
        if (discounts.Count > 0)
            await Repository<SalesOrderDiscount>().InsertManyAsync(discounts);
        var awards = result.Applied.SelectMany(x => x.Awards).ToList();
        var movements = new ResourceMovements(
            awards.Select(x => x.Charge).OfType<EngineCharge>().ToList(),
            awards.SelectMany(x => x.Gifts).Select(x => new StockMovement(x.StockId, x.BaseQuantity)).ToList());
        await MoveResourcesAsync(movements, 1);
        var log = new PromotionApplicationLog(GuidGenerator.Create())
        {
            SalesOrderId = id, ChangeType = result.Applied.Count > 0 ? PromotionChangeType.Apply : PromotionChangeType.NoOp,
            DiscountDelta = result.DiscountTotal, FreeItemDelta = awards.SelectMany(x => x.Gifts).Sum(x => x.Quantity),
            RawJson = JsonSerializer.Serialize(new OrderLog(movements, result, context.SkipsPromotion), PromotionRules.Json)
        };
        await Repository<PromotionApplicationLog>().InsertAsync(log);
        SalesOrderDiscount NewDiscount(EngineApplied applied, EngineAward award, EngineCharge? charge,
            SalesOrderLine? giftLine = null) => new(GuidGenerator.Create())
        {
            SalesOrderId = id, PromotionProgramId = applied.ProgramId, PromotionBreakId = award.BreakId,
            SalesOrderLineId = giftLine?.Id ?? (award.LineIdx is { } lineIdx ? regularLineIds[lineIdx] : null),
            DiscountAmount = giftLine is null ? award.Discount : 0,
            FreeProductId = giftLine?.ProductId, FreeQuantity = giftLine?.Quantity,
            PromotionBudgetId = charge?.BudgetId, BudgetCost = charge?.Cost ?? 0, Description = award.BreakDescription
        };
    }

    // Số đơn chỉ do máy chủ cấp, trong giao dịch đang lưu đơn: lưu hỏng thì số được trả lại.
    private async Task<IssuedNumber> IssueOrderNoAsync(OrderType? type, Guid companyId, DateOnly date)
    {
        var company = await Repository<Company>().GetAsync(companyId);
        var orders = Repository<SalesOrder>();
        return await numbering.IssueAsync(type?.NumberingSequenceId, companyId, company.Code, date,
            text => orders.AnyAsync(x => x.OrderNo == text));
    }

    private SalesOrderDetailDto WithWarning(SalesOrderDetailDto detail, IssuedNumber? number) =>
        number is { NearlyExhausted: true }
            ? detail with
            {
                NumberingWarning = L["SO:NumberingWarning", number.Sequence.Name, number.Number, number.Sequence.MaxNumber]
            }
            : detail;

    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    public virtual async Task<PagedResultDto<SalesOrderListItemDto>> GetListAsync(SalesOrderListInput input)
    {
        var query = await Repository<SalesOrder>().GetQueryableAsync();
        if (input.Status.HasValue)
            query = query.Where(x => x.Status == input.Status);
        if (input.FromDate.HasValue)
            query = query.Where(x => x.OrderDate >= input.FromDate.Value);
        if (input.ToDate.HasValue)
            query = query.Where(x => x.OrderDate <= input.ToDate.Value);
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var search = input.Search.Trim().ToUpperInvariant();
            var customers = await Repository<Customer>().GetQueryableAsync();
            query = query.Where(x => x.OrderNo.Contains(search) ||
                customers.Any(c => c.Id == x.CustomerId && (c.Code.ToUpper().Contains(search) || c.Name.ToUpper().Contains(search))));
        }
        var count = await AsyncExecuter.LongCountAsync(query);
        var orders = await AsyncExecuter.ToListAsync(query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.CreationTime)
            .ThenBy(x => x.OrderNo).Skip(input.SkipCount).Take(input.MaxResultCount));
        var ids = orders.Select(x => x.CustomerId).Distinct().ToArray();
        var names = (await Repository<Customer>().GetListAsync(x => ids.Contains(x.Id))).ToDictionary(x => x.Id, x => x.Name);
        var channelIds = orders.Select(x => x.PromotionChannelId).OfType<Guid>().Distinct().ToArray();
        var channels = (await Repository<PromotionChannel>().GetListAsync(x => channelIds.Contains(x.Id)))
            .ToDictionary(x => x.Id, x => x.Name);
        var typeIds = orders.Select(x => x.OrderTypeId).OfType<Guid>().Distinct().ToArray();
        var types = (await Repository<OrderType>().GetListAsync(x => typeIds.Contains(x.Id))).ToDictionary(x => x.Id, x => x.Name);
        var companyIds = orders.Select(x => x.CompanyId).Distinct().ToArray();
        var companies = (await Repository<Company>().GetListAsync(x => companyIds.Contains(x.Id))).ToDictionary(x => x.Id, x => x.Name);
        return new(count, orders.Select(x => Header(x, names[x.CustomerId],
            x.PromotionChannelId is { } channel ? channels.GetValueOrDefault(channel) : null,
            x.OrderTypeId is { } type ? types.GetValueOrDefault(type) : null,
            companies.GetValueOrDefault(x.CompanyId))).ToList());
    }

    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    public virtual async Task<SalesOrderDetailDto> GetAsync(Guid id) => await DetailAsync(await Repository<SalesOrder>().GetAsync(id));

    [Authorize(AbpDemoPermissions.SalesOrders.Default)]
    [Authorize(AbpDemoPermissions.SalesOrders.Cancel)]
    public virtual async Task<SalesOrderDetailDto> CancelAsync(Guid id, string? concurrencyStamp = null)
    {
        using var operation = unitOfWork.Begin(requiresNew: true, isTransactional: true, isolationLevel: IsolationLevel.Serializable);
        var order = await Repository<SalesOrder>().GetAsync(id);
        if (order.Status != SalesOrderStatus.Cancelled)
        {
            if (concurrencyStamp is not null && concurrencyStamp != order.ConcurrencyStamp)
                throw new BusinessException(PromotionErrorCodes.OrderChanged);
            if (order.Status == SalesOrderStatus.Confirmed)
            {
                var logs = await Repository<PromotionApplicationLog>().GetListAsync(x => x.SalesOrderId == id);
                var original = logs.SingleOrDefault()
                    ?? throw new BusinessException(PromotionErrorCodes.OrderLedgerInvalid);
                var log = JsonSerializer.Deserialize<OrderLog>(original.RawJson, PromotionRules.Json)
                    ?? throw new BusinessException(PromotionErrorCodes.OrderLedgerInvalid);
                await MoveResourcesAsync(log.Movements, -1);
            }
            order.Status = SalesOrderStatus.Cancelled;
            await Repository<SalesOrder>().UpdateAsync(order);
            await operation.SaveChangesAsync();
        }
        var detail = await DetailAsync(order);
        await operation.CompleteAsync();
        return detail;
    }

    private async Task MoveResourcesAsync(ResourceMovements movements, int sign)
    {
        foreach (var group in movements.Charges.GroupBy(x => x.BudgetId).OrderBy(x => x.Key))
        {
            var budget = await Repository<PromotionBudget>().GetAsync(group.Key);
            var change = sign * group.Sum(x => x.Cost);
            budget.UsedBudget += change;
            budget.RemainingBudget = budget.TotalBudget - budget.UsedBudget;
            await Repository<PromotionBudget>().UpdateAsync(budget);
        }
        foreach (var group in movements.Charges.Where(x => x.AllocationId.HasValue).GroupBy(x => x.AllocationId!.Value).OrderBy(x => x.Key))
        {
            var allocation = await Repository<PromotionBudgetAllocation>().GetAsync(group.Key);
            allocation.UsedAmount += sign * group.Sum(x => x.Cost);
            await Repository<PromotionBudgetAllocation>().UpdateAsync(allocation);
        }
        foreach (var group in movements.Stock.GroupBy(x => x.StockId).OrderBy(x => x.Key))
        {
            var stock = await Repository<ProductWarehouse>().GetAsync(group.Key);
            stock.QuantityOnHand -= sign * group.Sum(x => x.BaseQuantity);
            await Repository<ProductWarehouse>().UpdateAsync(stock);
        }
    }

    private async Task<CalculationContext> LoadAsync(SalesOrderInput input, bool includeOpen, bool useDefaultType = true)
    {
        if (input.OrderDate == default || input.CustomerId == Guid.Empty || input.Note?.Length > 2000 || input.Lines is not { Count: > 0 } || input.Lines.Any(x => x is null))
            throw new BusinessException(PromotionErrorCodes.OrderFields);

        var customer = await Repository<Customer>().GetAsync(input.CustomerId);
        if (input.CompanyId is { } company && company != customer.CompanyId)
            throw new BusinessException(PromotionErrorCodes.OrderCompanyMismatch);
        var orderType = input.OrderTypeId is { } typeId
            ? await Repository<OrderType>().FindAsync(typeId) ?? throw new BusinessException(PromotionErrorCodes.OrderTypeInvalid)
            : useDefaultType ? await DefaultTypeAsync() : null;
        if (input.PromotionChannelId is { } channel && !await Repository<PromotionChannel>().AnyAsync(x => x.Id == channel))
            throw new BusinessException(PromotionErrorCodes.OrderChannel);
        if (input.WarehouseLocationId is { } location)
        {
            var entry = await Repository<WarehouseLocation>().FindAsync(location);
            if (entry is null || !await Repository<Warehouse>().AnyAsync(x => x.Id == entry.WarehouseId && x.CompanyId == customer.CompanyId))
                throw new BusinessException(PromotionErrorCodes.OrderLocation);
        }

        var products = await catalog.GetProductsAsync();
        var requested = input.Lines.Select(x => x.ProductId).Distinct().ToArray();
        var active = (await Repository<Product>().GetListAsync(x => x.IsActive && requested.Contains(x.Id)))
            .Select(x => x.Id).ToHashSet();
        var lines = new List<EngineLine>();
        var subtotal = 0m;
        foreach (var row in input.Lines)
        {
            var idx = lines.Count + 1;
            if (!active.Contains(row.ProductId) || !products.TryGetValue(row.ProductId, out var product) ||
                product.Units.FirstOrDefault(x => x.Id == row.UomId) is not { Rate: > 0 } unit ||
                row.Quantity <= 0 || !PromotionManager.Fits(row.Quantity, 4))
                throw new BusinessException(PromotionErrorCodes.OrderLineInvalid).WithData("Idx", idx);

            var price = row.UnitPrice ?? decimal.Round(product.SalesPrice * unit.Rate, 2, MidpointRounding.AwayFromZero);
            if (price < 0 || !PromotionManager.Fits(price, 2) ||
                (row.Quantity >= 1 && price > 9_999_999_999_999_999.99m / row.Quantity))
                throw new BusinessException(PromotionErrorCodes.OrderLineInvalid).WithData("Idx", idx);
            var line = new EngineLine(idx, product, row.UomId, row.Quantity, price);
            subtotal += line.Amount;
            if (!PromotionManager.Fits(subtotal, 2))
                throw new BusinessException(PromotionErrorCodes.OrderAmountInvalid);
            lines.Add(line);
        }

        var confirmed = await Repository<SalesOrder>().GetListAsync(x => x.CustomerId == customer.Id &&
            x.Status == SalesOrderStatus.Confirmed);
        var previousOrders = confirmed.Select(x => x.Id).ToArray();
        var usedPrograms = (await Repository<SalesOrderDiscount>().GetListAsync(x => previousOrders.Contains(x.SalesOrderId)))
            .Select(x => x.PromotionProgramId).ToHashSet();
        var order = new EngineOrder(input.OrderDate, input.OrderTime, customer.CompanyId, customer.SalesPersonId,
            await catalog.GetCustomerAttributesAsync(customer, input.PromotionChannelId, input.WarehouseLocationId),
            lines, await HasCountedOrderAsync(confirmed), usedPrograms, includeOpen);
        // Loại đơn không tính khuyến mãi: engine không nhận chương trình nào nên không giảm, không tặng, không gợi ý.
        var programs = orderType is { ApplyPromotion: false } ? [] : await Repository<PromotionProgram>().GetListAsync();
        var tiers = (await Repository<PromotionBreak>().GetListAsync()).ToLookup(x => x.PromotionProgramId);
        var gifts = (await Repository<PromotionFreeItem>().GetListAsync()).ToLookup(x => x.PromotionProgramId);
        var exclusions = (await Repository<PromotionExclusion>().GetListAsync()).ToLookup(x => x.PromotionProgramId);
        var offers = programs.Select(x => new EngineOffer(x, tiers[x.Id].ToList(), gifts[x.Id].ToList(),
            exclusions[x.Id].Select(y => y.ExcludedPromotionProgramId).ToHashSet())).ToList();
        var allocations = (await Repository<PromotionBudgetAllocation>().GetListAsync()).ToLookup(x => x.PromotionBudgetId);
        var budgets = (await Repository<PromotionBudget>().GetListAsync()).ToDictionary(x => x.Id, x => new EngineBudget(x, allocations[x.Id].ToList()));
        var warehouses = (await Repository<Warehouse>().GetListAsync()).ToDictionary(x => x.Id, x => x.CompanyId);
        var stock = (await Repository<ProductWarehouse>().GetListAsync()).Select(x =>
            new EngineStock(x.Id, x.ProductId, x.WarehouseId, warehouses[x.WarehouseId], x.QuantityOnHand)).ToList();
        return new(customer, orderType, order, offers, new(products, stock, budgets));
    }

    // Đơn không tính khuyến mãi (đơn mẫu) không làm khách mất quyền «chỉ đơn đầu tiên».
    private async Task<bool> HasCountedOrderAsync(IReadOnlyList<SalesOrder> confirmed)
    {
        if (confirmed.Count == 0)
            return false;
        var skippingTypes = (await Repository<OrderType>().GetListAsync(x => !x.ApplyPromotion)).Select(x => x.Id).ToHashSet();
        bool SkippingType(SalesOrder order) => order.OrderTypeId is { } type && skippingTypes.Contains(type);
        // Đơn thường được xét trước để thường chỉ phải đọc một nhật ký.
        foreach (var order in confirmed.OrderBy(SkippingType))
        {
            var id = order.Id;
            var log = ReadLog(await Repository<PromotionApplicationLog>().GetListAsync(x => x.SalesOrderId == id));
            // Đơn đã xác nhận giữ đúng cách tính lúc xác nhận; chỉ đơn không có nhật ký mới xét theo loại hiện tại.
            if (!(log?.PromotionSkipped ?? SkippingType(order)))
                return true;
        }
        return false;
    }

    private Task<OrderType?> DefaultTypeAsync() => Repository<OrderType>().FindAsync(x => x.IsDefault);

    private static void EnsureTypeActive(OrderType? type)
    {
        if (type is { IsActive: false })
            throw new BusinessException(PromotionErrorCodes.OrderTypeInactive).WithData("Name", type.Name);
    }

    // Mọi màn tính khuyến mãi (thử tính, xem / lưu / xác nhận đơn) đều đi qua đây, nên mã xem lại và nhật ký đơn
    // dùng cùng một danh sách «CTKM bị loại» đã lọc.
    private EngineResult Calculate(CalculationContext context)
    {
        try
        {
            var result = engine.Calculate(context.Order, context.Offers, context.Resources);
            return WithoutOutOfPlay(result, context.Offers.Select(x => x.Program), context.Order.Date);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            Logger.LogWarning(exception, "Promotion calculation failed");
            var subtotal = context.Order.Lines.Sum(x => x.Amount);
            return new(subtotal, 0, subtotal, new Dictionary<int, decimal>(), [], [], [new(PromotionReason.ConfigurationError)])
            {
                CalculationFailed = true
            };
        }
    }

    // «CTKM bị loại» chỉ liệt kê chương trình còn có thể áp cho đơn này: bỏ chương trình đã hủy và chương trình đã hết hạn
    // so với ngày đơn, cho danh sách đỡ nhiễu. Chỉ bớt danh sách bị loại; chương trình được áp và tiền giảm không đổi.
    private static EngineResult WithoutOutOfPlay(EngineResult result, IEnumerable<PromotionProgram> programs, DateOnly orderDate)
    {
        var hidden = programs.Where(x => x.IsOutOfPlay(orderDate)).Select(x => x.Id).ToHashSet();
        return hidden.Count == 0 || !result.Rejected.Any(x => hidden.Contains(x.ProgramId)) ? result
            : result with { Rejected = result.Rejected.Where(x => !hidden.Contains(x.ProgramId)).ToList() };
    }

    // Đơn đã lưu từ trước giữ danh sách bị loại lúc xác nhận; khi xem lại cũng bỏ chương trình nay đã hủy, đã xoá
    // hoặc đã hết hạn so với ngày đơn.
    private async Task<IEnumerable<EngineRejected>> InPlayAsync(IReadOnlyList<EngineRejected> rejected, DateOnly orderDate)
    {
        if (rejected.Count == 0)
            return rejected;
        var ids = rejected.Select(x => x.ProgramId).Distinct().ToArray();
        List<PromotionProgram> programs;
        using (LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<ISoftDelete>())
            programs = await Repository<PromotionProgram>().GetListAsync(x => ids.Contains(x.Id));
        var hidden = programs.Where(x => x.IsDeleted || x.IsOutOfPlay(orderDate)).Select(x => x.Id).ToHashSet();
        return rejected.Where(x => !hidden.Contains(x.ProgramId));
    }

    // Gợi ý mua thêm chỉ để tham khảo: engine lỗi ở bước này thì bỏ gợi ý, không chặn việc lập đơn.
    private IReadOnlyList<EngineSuggestion> Suggest(CalculationContext context, IReadOnlySet<Guid> activeProducts)
    {
        try
        {
            return engine.Suggest(context.Order, context.Offers, context.Resources, activeProducts);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            Logger.LogWarning(exception, "Promotion suggestion failed");
            return [];
        }
    }

    private async Task<SalesOrderDetailDto> DetailAsync(SalesOrder order)
    {
        var id = order.Id;
        var customer = await Repository<Customer>().GetAsync(order.CustomerId);
        var lines = await Repository<SalesOrderLine>().GetListAsync(x => x.SalesOrderId == id);
        var discounts = await Repository<SalesOrderDiscount>().GetListAsync(x => x.SalesOrderId == id);
        var logs = await Repository<PromotionApplicationLog>().GetListAsync(x => x.SalesOrderId == id);
        var log = ReadLog(logs);
        var saved = log?.Result;
        var type = order.OrderTypeId is { } typeId ? await Repository<OrderType>().FindAsync(typeId) : null;
        var company = await Repository<Company>().FindAsync(order.CompanyId);
        var channel = order.PromotionChannelId is { } channelId
            ? await Repository<PromotionChannel>().FindAsync(channelId) : null;
        return new(Header(order, customer.Name, channel?.Name, type?.Name, company?.Name), order.OrderTime, order.CompanyId, order.SalesPersonId,
            order.PromotionChannelId, order.WarehouseLocationId, order.Note, await MapLinesAsync(lines),
            discounts.OrderBy(x => x.Id).Select(x => new SalesOrderDiscountDto(x.Id, x.PromotionProgramId, x.PromotionBreakId,
                x.SalesOrderLineId, x.DiscountAmount, x.FreeProductId, x.FreeQuantity, x.PromotionBudgetId, x.BudgetCost, x.Description)).ToList(),
            logs.OrderByDescending(x => x.CreationTime).Select(x => new SalesOrderLogDto(x.Id, x.CreationTime, x.ChangeType,
                x.DiscountDelta, x.FreeItemDelta, x.RawJson)).ToList())
        {
            ConcurrencyStamp = order.ConcurrencyStamp,
            OrderTypeId = order.OrderTypeId,
            // Đơn đã xác nhận giữ đúng cách tính lúc xác nhận, kể cả khi loại đơn được sửa về sau.
            PromotionSkipped = logs.Count > 0 ? log?.PromotionSkipped == true : type is { ApplyPromotion: false },
            GiftSelections = ReadGiftSelections(order),
            Applied = (saved?.Applied ?? []).Where(x => x.Explanation is not null).Select(MapApplied).ToList(),
            Rejected = (await InPlayAsync(saved?.Rejected ?? [], order.OrderDate)).Where(x => x.Explanation is not null)
                .Select(MapRejected).ToList()
        };
    }

    private async Task<PromotionSimulationDto> MapSimulationAsync(EngineResult result, CalculationContext context)
    {
        var lines = context.Order.Lines.Select(x => new SalesOrderLine(Guid.Empty)
        {
            Idx = x.Idx, ProductId = x.Product.Id, UomId = x.UomId, Quantity = x.Quantity, UnitPrice = x.UnitPrice,
            Amount = x.Amount, DiscountAmount = result.LineDiscounts.GetValueOrDefault(x.Idx)
        }).ToList();
        foreach (var applied in result.Applied)
            foreach (var gift in applied.Awards.SelectMany(x => x.Gifts))
                lines.Add(new(Guid.Empty) { Idx = lines.Count + 1, ProductId = gift.ProductId, UomId = gift.UomId,
                    Quantity = gift.Quantity, IsFreeItem = true, PromotionProgramId = applied.ProgramId,
                    WarehouseId = gift.WarehouseId, WarehouseLocationId = gift.WarehouseLocationId });
        var mappedLines = await MapLinesAsync(lines);
        return new(result.SubTotal, result.DiscountTotal, result.NetTotal, mappedLines,
            result.Applied.Select(MapApplied).ToList(), result.Rejected.Select(MapRejected).ToList(),
            result.Warnings.Select(x => new PromotionWarningDto(x.Reason, x.ProgramCode, x.ProductId,
                x.Explanation ?? L["Reason:" + x.Reason]) { Trace = x.Trace }).ToList());
    }

    private async Task<EngineResult> ExplainAsync(EngineResult result, EngineResources resources)
    {
        var explanation = LazyServiceProvider.LazyGetRequiredService<PromotionExplanation>();
        var refs = result.Applied.Count > 0 ||
            result.Rejected.Any(x => x.Trace?.Budget?.AllocateTo is not null || x.Trace?.CountingUnits?.Count > 0) ||
            result.Warnings.Any(x => x.Trace?.Budget?.AllocateTo is not null)
            ? await LazyServiceProvider.LazyGetRequiredService<PromotionReferenceLoader>().LoadAsync(includeRules: false)
            : new PromotionReferences();
        return result with
        {
            Applied = result.Applied.Select(x => x with { Explanation = explanation.DescribeApplied(x, refs, resources.Budgets) }).ToList(),
            Rejected = result.Rejected.Select(x => x with { Explanation = explanation.DescribeRejected(x, refs) }).ToList(),
            Warnings = result.Warnings.Select(x => x.Trace?.Budget is { } budget
                ? x with { Explanation = explanation.DescribeBudgetRejection(budget, refs) } : x).ToList()
        };
    }

    private static OrderLog? ReadLog(IEnumerable<PromotionApplicationLog> logs)
    {
        var original = logs.OrderBy(x => x.CreationTime).FirstOrDefault();
        if (original is null)
            return null;
        try
        {
            return JsonSerializer.Deserialize<OrderLog>(original.RawJson, PromotionRules.Json);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static PromotionAppliedDto MapApplied(EngineApplied x) =>
        new(x.ProgramId, x.Code, x.Description, x.Explanation ?? "",
            x.Awards.Select(a => new PromotionAwardDto(a.BreakId, a.BreakDescription, a.LineIdx, a.Times, a.Discount,
                a.Gifts.Select(g => new PromotionGiftResultDto(g.ProductId, g.UomId, g.Quantity, g.WarehouseId,
                    g.WarehouseLocationId)).ToList(), a.Trace)).ToList());

    private static PromotionRejectedDto MapRejected(EngineRejected x) =>
        new(x.ProgramId, x.Code, x.Description, x.Reason, x.Explanation ?? "") { Trace = x.Trace };

    private async Task<IReadOnlyList<SalesOrderLineDto>> MapLinesAsync(IReadOnlyList<SalesOrderLine> lines)
    {
        var productIds = lines.Select(x => x.ProductId).Distinct().ToArray();
        var unitIds = lines.Select(x => x.UomId).Distinct().ToArray();
        var products = (await Repository<Product>().GetListAsync(x => productIds.Contains(x.Id))).ToDictionary(x => x.Id);
        var units = (await Repository<UnitOfMeasure>().GetListAsync(x => unitIds.Contains(x.Id))).ToDictionary(x => x.Id);
        return lines.OrderBy(x => x.Idx).Select(x => new SalesOrderLineDto(x.Id == Guid.Empty ? null : x.Id, x.Idx,
            x.ProductId, products[x.ProductId].Code, products[x.ProductId].Name, x.UomId, units[x.UomId].Code,
            x.Quantity, x.UnitPrice, x.Amount, x.DiscountAmount, x.IsFreeItem, x.PromotionProgramId,
            x.WarehouseId, x.WarehouseLocationId, units[x.UomId].Name)).ToList();
    }

    private static SalesOrderListItemDto Header(SalesOrder x, string name, string? channel, string? type, string? company) =>
        new(x.Id, x.OrderNo, x.OrderDate, x.CustomerId, name, x.SubTotal, x.DiscountTotal, x.NetTotal, x.Status, channel)
        {
            OrderType = type, Company = company
        };

    private sealed record CalculationContext(Customer Customer, OrderType? OrderType, EngineOrder Order,
        IReadOnlyList<EngineOffer> Offers, EngineResources Resources)
    {
        public bool SkipsPromotion => OrderType is { ApplyPromotion: false };
    }
    internal sealed record StockMovement(Guid StockId, decimal BaseQuantity);
    internal sealed record ResourceMovements(IReadOnlyList<EngineCharge> Charges, IReadOnlyList<StockMovement> Stock);
    internal sealed record OrderLog(ResourceMovements Movements, EngineResult Result, bool PromotionSkipped = false);
}
