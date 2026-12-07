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

[Route("api/promotions/excel")]
[Authorize(AbpDemoPermissions.Promotions.Default)]
public class PromotionExcelController(IPromotionExcelAppService excel) : AbpController
{
    [HttpGet("template")]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    public async Task<IActionResult> GetTemplateAsync() => Download(await excel.GetTemplateAsync());

    [HttpGet("export")]
    [Authorize(AbpDemoPermissions.Promotions.Export)]
    public async Task<IActionResult> ExportAsync([FromQuery] PromotionListInput input) => Download(await excel.ExportAsync(input));

    [HttpGet("{id:guid}/export")]
    [Authorize(AbpDemoPermissions.Promotions.Export)]
    public async Task<IActionResult> ExportOneAsync(Guid id) => Download(await excel.ExportOneAsync(id));

    [HttpPost("check")]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<PromotionExcelResultDto> CheckAsync(IFormFile file, [FromForm] bool overwriteOpen, CancellationToken token)
    {
        using var content = new RemoteStreamContent(file.OpenReadStream(), file.FileName);
        return await excel.CheckImportAsync(new(content, overwriteOpen), token);
    }

    [HttpPost("import")]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    [RequestSizeLimit(6 * 1024 * 1024)]
    public async Task<PromotionExcelResultDto> ImportAsync(IFormFile file, [FromForm] bool overwriteOpen, CancellationToken token)
    {
        using var content = new RemoteStreamContent(file.OpenReadStream(), file.FileName);
        return await excel.ImportAsync(new(content, overwriteOpen), token);
    }

    private IActionResult Download(IRemoteStreamContent content) =>
        File(content.GetStream(), content.ContentType, content.FileName);
}
