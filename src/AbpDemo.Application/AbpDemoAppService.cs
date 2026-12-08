using System;
using System.Threading.Tasks;
using AbpDemo.Localization;
using Microsoft.Extensions.Logging;
using Volo.Abp;
using Volo.Abp.Application.Services;
using Volo.Abp.Uow;

namespace AbpDemo;

/* Inherit your application services from this class.
 */
public abstract class AbpDemoAppService : ApplicationService
{
    protected AbpDemoAppService()
    {
        LocalizationResource = typeof(AbpDemoResource);
    }

    /// <summary>
    /// Hai người cùng lưu thì cả hai đều qua bước kiểm tra; người sau chỉ bị cơ sở dữ liệu chặn bằng lỗi thô (chỉ mục
    /// duy nhất, giao dịch bị huỷ vì có người ghi chen). Khi lưu hỏng, <paramref name="explain"/> tra lại để trả lời
    /// người đó bằng lời dễ hiểu: ném lỗi nghiệp vụ, hoặc trả một kết quả thay thế. Không ra lý do thì để nguyên lỗi ban đầu.
    /// </summary>
    protected async Task<T> ReportingConflictAsync<T>(Func<Task<T>> save, Func<Exception, Task<T?>> explain) where T : class
    {
        try
        {
            return await save();
        }
        catch (Exception exception) when (exception is not (BusinessException or OperationCanceledException))
        {
            if (await ExplainConflictAsync(exception, explain) is { } answer)
                return answer;
            throw;
        }
    }

    /// <inheritdoc cref="ReportingConflictAsync{T}"/>
    protected Task ReportingConflictAsync(Func<Task> save, Func<Task> explain) =>
        ReportingConflictAsync<object>(async () =>
        {
            await save();
            return true;
        }, async _ =>
        {
            await explain();
            return null;
        });

    // Giao dịch đang chạy đã hỏng nên phải tra bằng đơn vị công việc khác. Tra không được thì để nguyên lỗi ban đầu.
    private async Task<T?> ExplainConflictAsync<T>(Exception failure, Func<Exception, Task<T?>> explain) where T : class
    {
        try
        {
            using var check = UnitOfWorkManager.Begin(requiresNew: true, isTransactional: false);
            return await explain(failure);
        }
        catch (Exception exception) when (exception is not (BusinessException or OperationCanceledException))
        {
            Logger.LogWarning(exception, "Could not explain why saving failed");
            return null;
        }
    }
}
