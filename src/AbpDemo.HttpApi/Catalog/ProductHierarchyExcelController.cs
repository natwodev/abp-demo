using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Volo.Abp.AspNetCore.Mvc;

namespace AbpDemo.Catalog;

[Route("api/catalog/product-hierarchy")]
[Authorize(AbpDemoPermissions.ProductHierarchies.Default)]
public class ProductHierarchyExcelController(IProductHierarchyAppService hierarchies) : AbpController
{
    [HttpGet("export")]
    public async Task<IActionResult> ExportAsync()
    {
        var file = await hierarchies.ExportAsync();
        return File(file.Content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.FileName);
    }
}
