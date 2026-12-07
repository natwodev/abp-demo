using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.AspNetCore.Mvc;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

[Route("api/promotions/{id:guid}/images")]
[Authorize]
[Authorize(AbpDemoPermissions.Promotions.Default)]
public class PromotionImageController(IPromotionImageAppService images) : AbpController
{
    [HttpGet]
    public Task<IReadOnlyList<PromotionImageDto>> GetListAsync(Guid id) => images.GetListAsync(id);

    [HttpPost]
    [RequestSizeLimit(6 * 1024 * 1024)]
    [Authorize(AbpDemoPermissions.Promotions.Update)]
    public async Task<PromotionImageDto> UploadAsync(Guid id, IFormFile file, CancellationToken token)
    {
        using var stream = new RemoteStreamContent(file.OpenReadStream(), file.FileName);
        return await images.UploadAsync(id, stream, token);
    }

    [HttpDelete("{imageId:guid}")]
    [Authorize(AbpDemoPermissions.Promotions.Update)]
    public Task DeleteAsync(Guid id, Guid imageId) => images.DeleteAsync(id, imageId);

    [HttpGet("{imageId:guid}/content")]
    public async Task<IActionResult> GetContentAsync(Guid id, Guid imageId)
    {
        var content = await images.GetContentAsync(id, imageId);
        Response.Headers.CacheControl = "private, no-store";
        Response.Headers.XContentTypeOptions = "nosniff";
        return File(content.GetStream(), content.ContentType);
    }
}
