using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Blazorise;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Logging;

namespace AbpDemo.Blazor.Components.Pages.Promotions;

public partial class SalesOrderEditor
{
    [Parameter] public Guid? Id { get; set; }
    [Inject] private ISalesOrderAppService Orders { get; set; } = default!;
    [Inject] private IAuthorizationService Permissions { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;

    private readonly SemaphoreSlim requests = new(1);
    private CancellationTokenSource? previewDelay;
    private long revision;
    private long customerRequest;
    private bool disposed;
    private Guid draftId;
    private Guid? loadedId;
    private Guid? duplicateId;
    private bool ready;
    private bool Ready => ready && loadedId == Id;
    private bool CanCreate { get; set; }
    private bool CanConfirm { get; set; }
    private bool CanCancel { get; set; }
    private bool Calculating { get; set; }
    private SalesOrderStatus Status => Detail?.Header.Status ?? SalesOrderStatus.Draft;
    private bool IsDraft => Status == SalesOrderStatus.Draft;
    private bool InputsDisabled => Busy || !CanCreate;
    private string? Notice { get; set; }
    // Giữ riêng với Notice: phải còn sau khi màn chuyển sang địa chỉ của đơn vừa cấp số và tính lại.
    private (Guid Order, string Text)? numberingWarning;
    private SalesOrderDetailDto? Detail { get; set; }
    private SalesOrderPreviewDto? Preview { get; set; }
    private SalesOrderInput Input { get; set; } = new();
    private DateOnly? OrderDate { get; set; }
    private SalesOrderEditorLookupsDto Lookups { get; set; } = new([], [], [], new Dictionary<Guid, IReadOnlyList<PromotionLookupDto>>());
    private SalesOrderCustomerDto? Customer { get; set; }
    private IReadOnlyList<SalesOrderGiftSelectionDto> Choices { get; set; } = [];
    private IReadOnlyList<SalesOrderGiftGroupDto>? GiftDialog { get; set; }
    private Dictionary<(Guid BreakId, int? LineIdx), HashSet<Guid>> GiftSelection { get; set; } = [];

    private SalesOrderTypeDto? SelectedType => Lookups.OrderTypes.FirstOrDefault(x => x.Id == Input.OrderTypeId);
    private bool PromotionSkipped => IsDraft ? SelectedType is { ApplyPromotion: false } : Detail?.PromotionSkipped == true;
    // Loại đã ngừng dùng chỉ còn hiện ở đơn đang mang nó.
    private IReadOnlyList<PromotionLookupDto> OrderTypeOptions => Lookups.OrderTypes
        .Where(x => x.IsActive || x.Id == Input.OrderTypeId || x.Id == Detail?.OrderTypeId)
        .Select(x => new PromotionLookupDto(x.Id, x.Code, x.IsActive ? x.Name : L["SO:InactiveType", x.Name].Value)).ToList();
    private IReadOnlyList<PromotionLookupDto> CompanyCustomers =>
        Lookups.Customers.Where(x => x.ParentId == Input.CompanyId).ToList();
    private bool CustomerLocked => Input.OrderTypeId is null || Input.CompanyId is null;
    private string? CustomerHint => Input.CompanyId is null ? L["SO:ChooseDistributorFirst"].Value
        : Input.OrderTypeId is null ? L["SO:ChooseOrderTypeFirst"].Value : null;

    private bool Valid => !CustomerLocked && Customer is not null && Input.CustomerId != Guid.Empty && OrderDate.HasValue && Input.Lines.Count > 0 &&
        Input.Lines.All(x => Units(x.ProductId).Any(y => y.Id == x.UomId) &&
            Fits(x.Quantity, 4) && x.Quantity > 0 && Fits(x.UnitPrice ?? 0, 2) && x.UnitPrice is not < 0);
    private decimal Subtotal => Preview?.Simulation.SubTotal ?? (IsDraft
        ? Input.Lines.Sum(x => Amount(x) ?? 0) : Detail?.Header.SubTotal ?? 0);
    private decimal Discount => Preview?.Simulation.DiscountTotal ?? (IsDraft ? 0 : Detail?.Header.DiscountTotal ?? 0);
    private decimal Net => Preview?.Simulation.NetTotal ?? (IsDraft ? Subtotal : Detail?.Header.NetTotal ?? 0);
    private IReadOnlyList<SalesOrderLineDto> FreeLines => (IsDraft ? Preview?.Simulation.Lines : Detail?.Lines)?
        .Where(x => x.IsFreeItem).ToList() ?? [];
    private IReadOnlyList<PromotionAppliedDto> Applied => (IsDraft ? Preview?.Simulation.Applied : Detail?.Applied) ?? [];
    private IReadOnlyList<PromotionRejectedDto> Rejected => (IsDraft ? Preview?.Simulation.Rejected : Detail?.Rejected) ?? [];

    protected override async Task OnParametersSetAsync()
    {
        if (Ready)
            return;
        ResetPreview();
        ++customerRequest;
        ready = false;
        Customer = null;
        Notice = null;
        var id = Id;
        loadedId = id;
        draftId = id ?? Guid.NewGuid();
        duplicateId = null;
        await RunAsync(async () =>
        {
            CanCreate = await Permissions.IsGrantedAsync(AbpDemoPermissions.SalesOrders.Create);
            CanConfirm = await Permissions.IsGrantedAsync(AbpDemoPermissions.SalesOrders.Confirm) &&
                (id.HasValue || CanCreate);
            CanCancel = await Permissions.IsGrantedAsync(AbpDemoPermissions.SalesOrders.Cancel);
            if (id is null && !CanCreate)
            {
                Error = L["SO:NoCreatePermission"];
                return;
            }
            Detail = id is { } key ? await RequestAsync(() => Orders.GetAsync(key)) : null;
            Lookups = IsDraft ? await RequestAsync(Orders.GetEditorLookupsAsync) : Lookups;
            if (Detail is { } order)
                await OpenDetailAsync(order);
            else
            {
                Input = new()
                {
                    OrderTypeId = DefaultTypeId, OrderTime = TimeOnly.FromDateTime(DateTime.Now), Lines = [new() { Quantity = 1 }]
                };
                OrderDate = DateOnly.FromDateTime(DateTime.Today);
                Choices = [];
            }
            ready = Id == id && !disposed;
        });
        if (Ready && IsDraft)
        {
            await RefreshAsync();
            if (Detail is { } draft && Input.CompanyId != draft.CompanyId)
                Notice ??= L["SO:CustomerMoved"];
        }
    }

    private Guid? DefaultTypeId => Lookups.OrderTypes.FirstOrDefault(x => x.IsDefault)?.Id;

    private async Task OpenDetailAsync(SalesOrderDetailDto order)
    {
        Detail = order;
        var customerId = order.Header.CustomerId;
        var draft = order.Header.Status == SalesOrderStatus.Draft;
        Input = new()
        {
            // Đơn nháp lập trước khi có loại đơn thì nhận loại mặc định khi mở ra sửa.
            OrderTypeId = order.OrderTypeId ?? (draft ? DefaultTypeId : null),
            // Máy chủ luôn lưu theo nhà phân phối hiện tại của khách, nên đơn nháp hiện đúng giá trị đó.
            CompanyId = (draft ? Lookups.Customers.FirstOrDefault(x => x.Id == customerId)?.ParentId : null) ?? order.CompanyId,
            CustomerId = customerId, OrderDate = order.Header.OrderDate, OrderTime = order.OrderTime,
            PromotionChannelId = order.PromotionChannelId, WarehouseLocationId = order.WarehouseLocationId,
            Note = order.Note, Lines = order.Lines.Where(x => !x.IsFreeItem).Select(x => new SalesOrderLineInput
            {
                ProductId = x.ProductId, UomId = x.UomId, Quantity = PromotionDisplay.Trim(x.Quantity),
                UnitPrice = PromotionDisplay.Trim(x.UnitPrice)
            }).ToList()
        };
        OrderDate = Input.OrderDate;
        Choices = order.GiftSelections;
        Customer = await RequestAsync(() => Orders.GetEditorCustomerAsync(customerId));
    }

    private Task ChangeOrderTypeAsync(Guid? id)
    {
        Input.OrderTypeId = id;
        Choices = [];
        return RefreshAsync();
    }

    private Task ChangeCompanyAsync(Guid? id)
    {
        Input.CompanyId = id;
        return CompanyCustomers.Any(x => x.Id == Input.CustomerId) ? RefreshAsync() : ChangeCustomerAsync(null);
    }

    private async Task ChangeCustomerAsync(Guid? value)
    {
        Input.CustomerId = value.GetValueOrDefault();
        Input.WarehouseLocationId = null;
        Choices = [];
        Customer = null;
        ResetPreview();
        Notice = Error = null;
        var request = ++customerRequest;
        if (value is not { } id)
            return;
        try
        {
            var customer = await RequestAsync(() => Orders.GetEditorCustomerAsync(id));
            if (request != customerRequest || disposed)
                return;
            Customer = customer;
            await RefreshAsync();
        }
        catch (Exception exception)
        {
            if (request == customerRequest && !disposed)
                ShowError(exception);
        }
    }

    private Task ChangeChannelAsync(Guid? id)
    {
        Input.PromotionChannelId = id;
        return RefreshAsync();
    }

    private Task ChangeLocationAsync(Guid? id)
    {
        Input.WarehouseLocationId = id;
        return RefreshAsync();
    }

    private Task AddLineAsync()
    {
        Input.Lines.Add(new() { Quantity = 1 });
        return RefreshAsync();
    }

    private Task QuantityKeyAsync(KeyboardEventArgs args) => args.Key == "Enter" ? AddLineAsync() : Task.CompletedTask;

    private Task RemoveLineAsync(SalesOrderLineInput line)
    {
        Input.Lines.Remove(line);
        Choices = [];
        return RefreshAsync();
    }

    private Task ChangeProductAsync(SalesOrderLineInput line, Guid? id)
    {
        line.ProductId = id.GetValueOrDefault();
        Choices = [];
        var product = Lookups.Products.FirstOrDefault(x => x.Id == id);
        var units = Units(line.ProductId);
        return ChangeUnitAsync(line, (units.FirstOrDefault(x => x.Id == product?.BaseUomId) ?? units.FirstOrDefault())?.Id);
    }

    private Task ChangeUnitAsync(SalesOrderLineInput line, Guid? id)
    {
        line.UomId = id.GetValueOrDefault();
        line.UnitPrice = id.HasValue ? DefaultPrice(line) : null;
        return RefreshAsync();
    }

    private Task ChangeQuantityAsync(SalesOrderLineInput line, decimal? value)
    {
        line.Quantity = value.GetValueOrDefault();
        return RefreshAsync();
    }

    private IReadOnlyList<PromotionLookupDto> Units(Guid product) => Lookups.Units.GetValueOrDefault(product) ?? [];
    private string? SavedProduct(SalesOrderLineInput line) => Detail?.Lines.FirstOrDefault(x => x.ProductId == line.ProductId)?.ProductName;
    private decimal DefaultPrice(SalesOrderLineInput line)
    {
        var product = Lookups.Products.FirstOrDefault(x => x.Id == line.ProductId);
        var unit = Units(line.ProductId).FirstOrDefault(x => x.Id == line.UomId);
        return PromotionDisplay.Trim(decimal.Round((product?.Price ?? 0) * (unit?.ConversionRate ?? 0), 2, MidpointRounding.AwayFromZero));
    }

    private static bool Fits(decimal value, int scale) => value >= 0 && decimal.Round(value, scale) == value &&
        value <= (scale == 4 ? 99_999_999_999_999.9999m : 9_999_999_999_999_999.99m);

    private decimal? Amount(SalesOrderLineInput line)
    {
        var price = line.UnitPrice ?? DefaultPrice(line);
        return line.ProductId == Guid.Empty || !Fits(line.Quantity, 4) || !Fits(price, 2) ||
            (line.Quantity >= 1 && price > 9_999_999_999_999_999.99m / line.Quantity)
            ? null : decimal.Round(line.Quantity * price, 2, MidpointRounding.AwayFromZero);
    }

    private string LineAmount(SalesOrderLineInput line) => Amount(line) is { } amount ? Money(amount) : "—";

    private string Available(SalesOrderLineInput line)
    {
        var rate = Units(line.ProductId).FirstOrDefault(x => x.Id == line.UomId)?.ConversionRate;
        return Customer is not null && rate is > 0
            ? Number(decimal.Floor(Customer.Stock.GetValueOrDefault(line.ProductId) / rate.Value * 10_000) / 10_000) : "—";
    }

    private void ResetPreview()
    {
        ++revision;
        previewDelay?.Cancel();
        Preview = null;
        Calculating = false;
        CloseGifts();
    }

    private async Task RefreshAsync()
    {
        ResetPreview();
        Notice = Error = null;
        if (!Valid || disposed)
            return;

        var current = revision;
        using var delay = new CancellationTokenSource();
        previewDelay = delay;
        var input = Snapshot();
        Calculating = true;
        try
        {
            await Task.Delay(300, delay.Token);
            var result = await RequestAsync(() => Orders.PreviewAsync(input), delay.Token);
            if (revision == current && !disposed)
                SetPreview(result);
        }
        catch (OperationCanceledException) when (delay.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (revision == current && !disposed)
                ShowError(exception);
        }
        finally
        {
            if (previewDelay == delay)
                previewDelay = null;
            if (revision == current)
                Calculating = false;
        }
    }

    private async Task<T> RequestAsync<T>(Func<Task<T>> action, CancellationToken cancellationToken = default)
    {
        await requests.WaitAsync(cancellationToken);
        try { return await action(); }
        finally { requests.Release(); }
    }

    private void ShowError(Exception exception)
    {
        Error = ErrorConverter.Convert(exception).Message;
        if (exception is not Volo.Abp.IBusinessException)
            Log.LogWarning(exception, "Sales order editor request failed");
    }

    private SalesOrderPreviewInput Snapshot() => new()
    {
        Order = new()
        {
            CustomerId = Input.CustomerId, OrderTypeId = Input.OrderTypeId, CompanyId = Input.CompanyId,
            OrderDate = OrderDate.GetValueOrDefault(), OrderTime = Input.OrderTime,
            PromotionChannelId = Input.PromotionChannelId, WarehouseLocationId = Input.WarehouseLocationId,
            Note = Input.Note, Lines = Input.Lines.Select(x => new SalesOrderLineInput
            {
                ProductId = x.ProductId, UomId = x.UomId, Quantity = x.Quantity, UnitPrice = x.UnitPrice ?? DefaultPrice(x)
            }).ToList()
        },
        GiftSelections = Choices.ToList()
    };

    private SalesOrderWriteInput WriteInput() => new()
    {
        Preview = Snapshot(), ReviewToken = Preview?.ReviewToken, ConcurrencyStamp = Detail?.ConcurrencyStamp
    };

    private void SetPreview(SalesOrderPreviewDto preview)
    {
        Preview = preview;
        Choices = preview.GiftGroups.Where(x => !x.Pending && x.Options.Any(o => o.CanSelect))
            .Select(x => new SalesOrderGiftSelectionDto(x.BreakId, x.LineIdx, x.Selected)).ToList();
    }

    private Task AddSuggestionAsync(SalesOrderSuggestionDto suggestion)
    {
        if (suggestion.LineIdx is { } idx)
            Input.Lines[idx - 1].Quantity = PromotionDisplay.Trim(Input.Lines[idx - 1].Quantity + suggestion.Quantity);
        else
        {
            var line = new SalesOrderLineInput
            {
                ProductId = suggestion.ProductId, UomId = suggestion.UomId, Quantity = PromotionDisplay.Trim(suggestion.Quantity)
            };
            line.UnitPrice = DefaultPrice(line);
            Input.Lines.Add(line);
        }
        return RefreshAsync();
    }

    private string SuggestionText(SalesOrderSuggestionDto suggestion)
    {
        var benefits = new List<string>();
        if (suggestion.Percent is { } percent)
            benefits.Add(L["SO:BenefitPercent", Number(percent)]);
        else if (suggestion.Discount > 0)
            benefits.Add(L["SO:BenefitDiscount", Money(suggestion.Discount)]);
        if (suggestion.Gifts.Count > 0)
        {
            var gifts = string.Join(", ", suggestion.Gifts.Select(x => $"{Number(x.Quantity)} {x.Unit} {x.Product}"));
            benefits.Add(L[suggestion.ChooseOne ? "SO:BenefitChoice" : "SO:BenefitGift", gifts]);
        }
        return L["SO:SuggestionText", Number(suggestion.Quantity), suggestion.Unit, suggestion.Product, string.Join(" · ", benefits)];
    }

    private async Task SaveAsync()
    {
        if (!Valid)
            return;
        SalesOrderDetailDto? saved = null;
        await RunAsync(async () => saved = await RequestAsync(() => Orders.SaveDraftAsync(draftId, WriteInput())));
        if (saved is null)
            return;
        Detail = saved;
        Choices = saved.GiftSelections;
        KeepNumberingWarning(saved);
        if (Id is null)
            Navigation.NavigateTo($"sales-orders/{saved.Header.Id}");
        else
        {
            await RefreshAsync();
            Notice ??= L["SO:DraftSaved"];
        }
    }

    private async Task ConfirmOrderAsync()
    {
        if (Busy || Preview is null || !Valid)
            return;
        if (Preview.NeedsGiftSelection)
        {
            OpenGifts();
            return;
        }
        var input = WriteInput();
        SalesOrderConfirmationDto? result = null;
        await RunAsync(async () => result = await RequestAsync(() => Orders.ConfirmOrderAsync(draftId, input)));
        if (result?.Review is { } review)
        {
            SetPreview(review);
            Notice = L[review.CalculationFailed ? "SO:ConfirmWithoutPromotion" : "SO:ReviewChanged"];
            if (review.NeedsGiftSelection)
                OpenGifts();
        }
        if (result?.Order is { } confirmed)
        {
            // Lời nhắc «bấm lần nữa» / «đơn đã đổi» của lượt trước không còn đúng khi đã xác nhận.
            Notice = null;
            KeepNumberingWarning(confirmed);
            ResetPreview();
            if (Id is null)
                Navigation.NavigateTo($"sales-orders/{confirmed.Header.Id}");
            else
                await RunAsync(() => OpenDetailAsync(confirmed));
        }
    }

    private async Task CancelOrderAsync()
    {
        if (Detail is not { } order || !await ConfirmAsync("PromoUI:ConfirmCancelOrder"))
            return;
        await RunAsync(async () =>
        {
            var cancelled = await RequestAsync(() => Orders.CancelAsync(order.Header.Id, order.ConcurrencyStamp));
            ResetPreview();
            await OpenDetailAsync(cancelled);
        });
    }

    private async Task DeleteAsync()
    {
        if (Detail is not { ConcurrencyStamp: { } stamp } order || !await ConfirmAsync("SO:ConfirmDelete"))
            return;
        var deleted = false;
        await RunAsync(async () => deleted = await RequestAsync(async () =>
        {
            await Orders.DeleteDraftAsync(order.Header.Id, stamp);
            return true;
        }));
        if (deleted)
            Navigation.NavigateTo("sales-orders");
    }

    private async Task DuplicateAsync()
    {
        if (Detail is not { } order)
            return;
        var id = duplicateId ??= Guid.NewGuid();
        SalesOrderDetailDto? duplicate = null;
        await RunAsync(async () => duplicate = await RequestAsync(() => Orders.DuplicateAsync(order.Header.Id, id)));
        if (duplicate is not null)
        {
            KeepNumberingWarning(duplicate);
            Navigation.NavigateTo($"sales-orders/{duplicate.Header.Id}");
        }
    }

    private void KeepNumberingWarning(SalesOrderDetailDto saved)
    {
        if (saved.NumberingWarning is { } text)
            numberingWarning = (saved.Header.Id, text);
    }

    private bool GiftSelectionValid => GiftDialog?.All(group => !group.ChooseOne || !group.Options.Any(x => x.CanSelect) ||
        GiftSelection[(group.BreakId, group.LineIdx)].Count == 1) == true;

    private string GiftLine(int? idx) => idx.HasValue ? L["SO:GiftLine", idx].Value : "";
    private void OpenGifts()
    {
        GiftDialog = Preview?.GiftGroups;
        GiftSelection = (GiftDialog ?? []).ToDictionary(x => (x.BreakId, x.LineIdx), x =>
            (x.Pending && !x.ChooseOne ? x.Options.Where(o => o.CanSelect).Select(o => o.Id) : x.Selected).ToHashSet());
    }

    private void ToggleGift(SalesOrderGiftGroupDto group, Guid id, bool selected)
    {
        var choices = GiftSelection[(group.BreakId, group.LineIdx)];
        if (group.ChooseOne)
            choices.Clear();
        if (selected)
            choices.Add(id);
        else
            choices.Remove(id);
    }

    private void CloseGifts() => GiftDialog = null;
    private Task CloseGiftsAsync(ModalClosingEventArgs args)
    {
        CloseGifts();
        return Task.CompletedTask;
    }

    private Task ApplyGiftsAsync()
    {
        Choices = (GiftDialog ?? []).Where(x => x.Options.Any(o => o.CanSelect))
            .Select(x => new SalesOrderGiftSelectionDto(x.BreakId, x.LineIdx, GiftSelection[(x.BreakId, x.LineIdx)].ToList())).ToList();
        return RefreshAsync();
    }

    public void Dispose()
    {
        disposed = true;
        ++customerRequest;
        previewDelay?.Cancel();
    }
}
