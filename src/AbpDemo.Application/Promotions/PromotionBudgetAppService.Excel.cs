using System;
using System.Data;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Localization;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;
using Volo.Abp;
using Volo.Abp.Auditing;
using Volo.Abp.Content;
using Volo.Abp.Localization;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

public partial class PromotionBudgetAppService
{
    [RemoteService(false)]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    public virtual async Task<IRemoteStreamContent> GetTemplateAsync()
    {
        using var culture = CultureHelper.Use("vi");
        return Workbook(await GetTargetsAsync()).Write([], template: true);
    }

    [RemoteService(false)]
    public virtual async Task<IRemoteStreamContent> ExportAsync(PromotionBudgetListInput input, Guid? id = null)
    {
        using var culture = CultureHelper.Use("vi");
        var query = await FilterAsync(input);
        var rows = id is { } budgetId
            ? [await Repository<PromotionBudget>().GetAsync(budgetId)]
            : await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Take(500));
        var targets = await GetTargetsAsync();
        var details = new System.Collections.Generic.List<PromotionBudgetDetailDto>(rows.Count);
        foreach (var budget in rows)
            details.Add(await DetailAsync(budget, targets));
        return Workbook(targets).Write(details, template: false);
    }

    [RemoteService(false)]
    [DisableAuditing]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    public virtual Task<PromotionExcelResultDto> CheckImportAsync(PromotionExcelInput input, CancellationToken token = default) =>
        ProcessAsync(input, commit: false, token);

    [RemoteService(false)]
    [DisableAuditing]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    public virtual async Task<PromotionExcelResultDto> ImportAsync(PromotionExcelInput input, CancellationToken token = default)
    {
        var manager = LazyServiceProvider.LazyGetRequiredService<IUnitOfWorkManager>();
        using var operation = manager.Begin(requiresNew: true, isTransactional: true, isolationLevel: IsolationLevel.Serializable);
        var result = await ProcessAsync(input, commit: true, token);
        await operation.CompleteAsync(token);
        return result;
    }

    private async Task<PromotionExcelResultDto> ProcessAsync(PromotionExcelInput input, bool commit, CancellationToken token)
    {
        using var culture = CultureHelper.Use("vi");
        var result = new WorkbookRead();
        var targets = await GetTargetsAsync();
        var workbook = Workbook(targets);
        if (input.File is null || !string.Equals(Path.GetExtension(input.File.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
        {
            workbook.FileIssue(result, "FileType");
            return result.ToResult();
        }

        MemoryStream file;
        try { file = await PromotionFile.ReadAsync(input.File, "AbpDemo:ExcelFileSize", token); }
        catch (BusinessException)
        {
            workbook.FileIssue(result, "FileSize");
            return result.ToResult();
        }

        using var content = file;
        var plans = workbook.Read(content, result)
            .Select(x => (x.Row, x.Input, Budget: new PromotionBudget(GuidGenerator.Create()))).ToList();
        foreach (var (row, draft, budget) in plans)
        {
            try { await ValidateAsync(draft, budget, [], [], linked: false, used: false, targets); }
            catch (BusinessException ex)
            {
                workbook.BusinessIssue(result, row, ex.Data["Field"] as string, L[ex.Code!]);
            }
        }

        if (!commit || result.ErrorCount > 0)
            return result.ToResult();

        foreach (var (_, draft, budget) in plans)
            await InsertBudgetAsync(budget, draft);
        await CurrentUnitOfWork!.SaveChangesAsync(token);
        return result.ToResult(plans.Count);
    }

    private PromotionBudgetWorkbook Workbook(PromotionBudgetTargetsDto targets) =>
        new(LazyServiceProvider.LazyGetRequiredService<IStringLocalizer<AbpDemoResource>>(), targets);
}
