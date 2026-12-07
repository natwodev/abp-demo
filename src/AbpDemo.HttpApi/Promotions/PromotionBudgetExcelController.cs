using System;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

[Route("api/promotion-budgets/excel")]
[Authorize(AbpDemoPermissions.Promotions.Budgets)]
public class PromotionBudgetExcelController(IPromotionBudgetExcelAppService excel) : AbpController
{
    [HttpGet("template")]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    public async Task<IActionResult> GetTemplateAsync() => Download(await excel.GetTemplateAsync());

    [HttpGet("export")]
    public async Task<IActionResult> ExportAsync([FromQuery] PromotionBudgetListInput input, [FromQuery] Guid? id) =>
        Download(await excel.ExportAsync(input, id));

    [HttpPost("check")]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<PromotionExcelResultDto> CheckAsync(IFormFile file, CancellationToken token)
    {
        using var content = new RemoteStreamContent(file.OpenReadStream(), file.FileName);
        return await excel.CheckImportAsync(new(content), token);
    }

    [HttpPost("import")]
    [Authorize(AbpDemoPermissions.Promotions.BudgetsManage)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<PromotionExcelResultDto> ImportAsync(IFormFile file, CancellationToken token)
    {
        using var content = new RemoteStreamContent(file.OpenReadStream(), file.FileName);
        return await excel.ImportAsync(new(content), token);
    }

    private IActionResult Download(IRemoteStreamContent content) =>
        File(content.GetStream(), content.ContentType, content.FileName);
}
