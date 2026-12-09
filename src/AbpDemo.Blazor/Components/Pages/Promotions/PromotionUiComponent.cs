using System;
using System.Globalization;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Volo.Abp.AspNetCore.ExceptionHandling;

namespace AbpDemo.Blazor.Components.Pages.Promotions;

public abstract class PromotionUiComponent : AbpDemoComponentBase
{
    [Inject] protected IExceptionToErrorInfoConverter ErrorConverter { get; set; } = default!;
    [Inject] protected ILogger<PromotionUiComponent> Log { get; set; } = default!;
    [Inject] protected IJSRuntime Browser { get; set; } = default!;

    protected bool Busy { get; private set; }
    protected string? Error { get; set; }

    protected async Task RunAsync(Func<Task> operation)
    {
        if (Busy)
            return;

        Busy = true;
        Error = null;
        try
        {
            await operation();
        }
        catch (Exception exception)
        {
            Error = Describe(exception);
        }
        finally
        {
            Busy = false;
        }
    }

    /// <summary>Lời báo lỗi cho người dùng (lỗi lạ thì ghi log).</summary>
    protected string Describe(Exception exception)
    {
        var info = ErrorConverter.Convert(exception);
        var message = info.Message ?? string.Empty;
        if (info.ValidationErrors is { Length: > 0 } errors)
            message += " " + string.Join(" ", Array.ConvertAll(errors, x => x.Message));
        if (exception is not (Volo.Abp.IBusinessException or Volo.Abp.Validation.AbpValidationException))
            Log.LogWarning(exception, "Promotion UI action failed");
        return message;
    }

    protected async Task<bool> ConfirmAsync(string key) =>
        await Browser.InvokeAsync<bool>("confirm", L[key].Value);

    protected string Label<T>(T value) where T : struct, Enum => L[$"Enum:{typeof(T).Name}.{value}"];
    protected string StatusText(PromotionStatus status, int? order, int total) =>
        status == PromotionStatus.PendingApproval && order.HasValue
            ? L["PromoUI:PendingStep", Label(status), order.Value, total] : Label(status);
    protected static string Date(DateOnly? value) => value?.ToString("d", CultureInfo.CurrentCulture) ?? "—";
    protected static string Number(decimal value) => value.ToString("#,0.####", CultureInfo.CurrentCulture);
    protected string FormatBudget(decimal value, BudgetUnit unit) =>
        unit == BudgetUnit.Amount ? L["Explanation:Money", Number(value)] : Number(value);

    protected string Money(decimal value) => L["Explanation:Money", PromotionDisplay.Amount(value, CultureInfo.CurrentCulture)];
    protected static string Stamp(DateTime value) => value.ToString("g", CultureInfo.CurrentCulture);
}
