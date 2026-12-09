using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Components;

namespace AbpDemo.Blazor.Components.Pages.Promotions;

public partial class PromotionSimulator
{
    private const decimal MaxOrderAmount = 9_999_999_999_999_999.99m;
    [Inject] private IPromotionLookupAppService Lookups { get; set; } = default!;
    [Inject] private ISalesOrderAppService Orders { get; set; } = default!;
    [SupplyParameterFromQuery(Name = "includeOpen")] public bool? IncludeOpen { get; set; }

    private SalesOrderInput Order { get; set; } = new() { Lines = [new() { Quantity = 1 }] };
    private DateOnly? OrderDate { get; set; } = DateOnly.FromDateTime(DateTime.Today);
    private IReadOnlyList<PromotionLookupDto> Customers { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Products { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Channels { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Locations { get; set; } = [];
    private readonly Dictionary<Guid, IReadOnlyList<PromotionLookupDto>> Units = [];
    private PromotionSimulationDto? Result { get; set; }
    private SalesOrderDetailDto? Saved { get; set; }
    // Lựa chọn hàng tặng giữ qua các lần tính như màn đơn hàng bán; đổi khách, đổi hay bỏ dòng hàng thì chọn lại.
    private IReadOnlyList<SalesOrderGiftSelectionDto> Choices { get; set; } = [];
    private bool GiftsOpen { get; set; }

    protected override Task OnInitializedAsync() => RunAsync(async () =>
    {
        Customers = await Lookups.GetCustomersAsync();
        Products = await Lookups.GetProductsAsync();
        Channels = await Lookups.GetDimensionValuesAsync("PROMOTION_CHANNEL");
    });

    protected override void OnParametersSet()
    {
        Order.IncludeOpen = IncludeOpen == true;
        Invalidate();
    }

    private void Invalidate()
    {
        Error = null;
        Result = null;
        Saved = null;
        GiftsOpen = false;
    }

    private Task ChangeCustomerAsync(Guid? customer) => RunAsync(async () =>
    {
        Locations = customer.HasValue ? await Lookups.GetCustomerLocationsAsync(customer.Value) : [];
        Order.CustomerId = customer ?? Guid.Empty;
        Order.WarehouseLocationId = null;
        Choices = [];
        Invalidate();
    });

    private void SetChannel(Guid? channel)
    {
        Order.PromotionChannelId = channel;
        Invalidate();
    }

    private void SetLocation(Guid? location)
    {
        Order.WarehouseLocationId = location;
        Invalidate();
    }

    private void AddLine()
    {
        Order.Lines.Add(new() { Quantity = 1 });
        Invalidate();
    }

    private void RemoveLine(SalesOrderLineInput line)
    {
        Order.Lines.Remove(line);
        Choices = [];
        Invalidate();
    }

    private Task ChangeProductAsync(SalesOrderLineInput line, Guid? productId) => RunAsync(async () =>
    {
        var product = Products.FirstOrDefault(x => x.Id == productId);
        if (productId is { } id && !Units.ContainsKey(id))
            Units[id] = await Lookups.GetUnitsAsync(id);
        line.ProductId = productId ?? Guid.Empty;
        Choices = [];
        var units = Units.GetValueOrDefault(line.ProductId) ?? [];
        ChangeUnit(line, (units.FirstOrDefault(x => x.Id == product?.BaseUomId) ?? units.FirstOrDefault())?.Id);
    });

    private void ChangeUnit(SalesOrderLineInput line, Guid? unitId)
    {
        line.UomId = unitId ?? Guid.Empty;
        line.UnitPrice = unitId is null ? null : DefaultPrice(line);
        Invalidate();
    }

    private decimal DefaultPrice(SalesOrderLineInput line)
    {
        var unit = Units.GetValueOrDefault(line.ProductId)?.FirstOrDefault(x => x.Id == line.UomId);
        var price = Products.FirstOrDefault(x => x.Id == line.ProductId)?.Price ?? 0;
        return decimal.Round(price * (unit?.ConversionRate ?? 0), 2, MidpointRounding.AwayFromZero);
    }

    private string LineAmount(SalesOrderLineInput line)
    {
        var price = line.UnitPrice ?? DefaultPrice(line);
        if (line.Quantity <= 0 || price is < 0 or > MaxOrderAmount ||
            (line.Quantity >= 1 && price > MaxOrderAmount / line.Quantity))
            return "—";
        return Money(decimal.Round(line.Quantity * price, 2, MidpointRounding.AwayFromZero));
    }

    private bool ValidateOrder()
    {
        if (Order.CustomerId == Guid.Empty || OrderDate is null)
            Error = L["PromoUI:OrderRequired"];
        else if (Order.Lines.Count == 0 || Order.Lines.Any(x =>
            x.ProductId == Guid.Empty || x.UomId == Guid.Empty || x.Quantity <= 0 || x.UnitPrice < 0))
            Error = L["PromoUI:InvalidLines"];
        else
        {
            Order.OrderDate = OrderDate.Value;
            return true;
        }
        return false;
    }

    // Còn quà chưa chọn thì tự mở hộp chọn quà; đóng hộp mà chưa chọn thì bấm «Tính khuyến mãi» lần nữa sẽ mở lại.
    private Task CalculateAsync() => RunAsync(async () =>
    {
        if (!ValidateOrder())
            return;
        await SimulateAsync();
        GiftsOpen = Result!.NeedsGiftSelection;
    });

    // Tính lại sau khi chọn quà: không tự mở lại hộp (nhóm không còn món nào chọn được thì vẫn chờ, mở lại sẽ thành vòng lặp).
    private Task RecalculateAsync() => RunAsync(async () =>
    {
        if (ValidateOrder())
            await SimulateAsync();
    });

    // Luôn gửi kèm lựa chọn (có thể rỗng) để chương trình bắt chọn quà chưa cộng quà cho tới khi chọn.
    private async Task SimulateAsync()
    {
        Order.GiftSelections = Choices.ToList();
        Result = await Orders.SimulateAsync(Order);
        Choices = Result.GiftGroups.Where(x => !x.Pending && x.Options.Any(o => o.CanSelect))
            .Select(x => new SalesOrderGiftSelectionDto(x.BreakId, x.LineIdx, x.Selected)).ToList();
    }

    private Task SaveAsync() => RunAsync(async () =>
    {
        if (Saved is not null || !ValidateOrder())
            return;
        if (Result is null)
            await SimulateAsync();
        // Như nút «Xác nhận» của đơn hàng bán: còn quà chưa chọn thì mở hộp chọn quà, chưa lưu.
        if (Result!.NeedsGiftSelection)
        {
            GiftsOpen = true;
            return;
        }
        Order.GiftSelections = Choices.ToList();
        Saved = await Orders.CreateAsync(Order);
        Result = null;
    });

    private void OpenGifts() => GiftsOpen = Result?.GiftGroups.Count > 0;

    private Task ApplyGiftsAsync(IReadOnlyList<SalesOrderGiftSelectionDto> selections)
    {
        Choices = selections;
        GiftsOpen = false;
        return RecalculateAsync();
    }

    private void Reset()
    {
        Order = new() { IncludeOpen = IncludeOpen == true, Lines = [new() { Quantity = 1 }] };
        OrderDate = DateOnly.FromDateTime(DateTime.Today);
        Locations = [];
        Choices = [];
        Invalidate();
    }

    private static string GiftLabel(PromotionSimulationDto result, PromotionGiftResultDto gift)
    {
        var line = result.Lines.FirstOrDefault(x => x.ProductId == gift.ProductId && x.UomId == gift.UomId);
        return $"{Number(gift.Quantity)} {line?.UomName ?? line?.UomCode ?? gift.UomId.ToString()} · {line?.ProductName ?? gift.ProductId.ToString()}";
    }
}
