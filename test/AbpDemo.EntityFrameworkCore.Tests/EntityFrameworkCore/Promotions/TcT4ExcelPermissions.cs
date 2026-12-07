using System.IO;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using ClosedXML.Excel;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Content;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public class TcT4ExcelPermissions : TcT4AuthorizationTestBase
{
    private const string View = AbpDemoPermissions.Promotions.Budgets;
    private const string Manage = AbpDemoPermissions.Promotions.BudgetsManage;
    private IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPromotionBudgetExcelAppService Excel => GetRequiredService<IPromotionBudgetExcelAppService>();

    [Fact]
    public async Task T4_114_Director_with_view_permission_can_export_a_budget()
    {
        const string role = "GiamDocKD";
        await GrantAsync(role, View);
        using var principal = AsRole(role);
        await AssertViewOnlyAsync();
        var budget = Assert.Single((await Budgets.GetListAsync(new() { Search = "NS-TIEN" })).Items);

        using var file = await Excel.ExportAsync(new(), budget.Id);
        using var book = new XLWorkbook(file.GetStream());

        Assert.Equal(".xlsx", Path.GetExtension(file.FileName));
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", file.ContentType);
        Assert.Equal("NS-TIEN", book.Worksheet("Ngân sách").Cell("A4").GetString());
    }

    [Fact]
    public async Task T4_115_Direct_import_requires_manage_permission()
    {
        const string manager = "T4ExcelManager";
        const string viewer = "TruongPhongKD";
        const string budgetCode = "T4-X-QUYEN";
        await GrantAsync(manager, View, Manage);
        await GrantAsync(viewer, View);
        byte[] bytes;
        using (AsRole(manager))
        using (var file = await Excel.GetTemplateAsync())
        using (var book = new XLWorkbook(file.GetStream()))
        using (var stream = new MemoryStream())
        {
            var budget = book.Worksheet("Ngân sách");
            budget.Cell("A4").Value = budgetCode;
            budget.Cell("B4").Value = "Quỹ thử quyền";
            budget.Cell("C4").Value = "Company";
            budget.Cell("D4").Value = "Portion";
            budget.Cell("E4").Value = "15/12/2026";
            budget.Cell("F4").Value = "31/12/2026";
            budget.Cell("G4").Value = 100;
            book.SaveAs(stream);
            bytes = stream.ToArray();
            using var check = new RemoteStreamContent(new MemoryStream(bytes), "ngan-sach.xlsx");
            Assert.True((await Excel.CheckImportAsync(new(check))).IsValid);
        }

        using var principal = AsRole(viewer);
        await AssertViewOnlyAsync();
        using var payload = new RemoteStreamContent(new MemoryStream(bytes), "ngan-sach.xlsx");

        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Excel.ImportAsync(new(payload)));

        Assert.Empty((await Budgets.GetListAsync(new() { Search = budgetCode })).Items);
    }

    private async Task AssertViewOnlyAsync()
    {
        var checker = GetRequiredService<IPermissionChecker>();
        Assert.True(await checker.IsGrantedAsync(View));
        Assert.False(await checker.IsGrantedAsync(Manage));
    }
}
