using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Identity;
using Volo.Abp.Identity;
using Volo.Abp.Localization;
using Volo.Abp.Security.Claims;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace AbpDemo.EntityFrameworkCore.Promotions;

/// <summary>
/// Danh sách CTKM: mới tạo lên đầu, có ngày giờ và tên đăng nhập người tạo / sửa.
/// Dùng đồng hồ thật nên chương trình tạo sau có giờ tạo muộn hơn.
/// </summary>
[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class PromotionListTests : AbpDemoEntityFrameworkCoreTestBase
{
    private readonly IPromotionAppService programs;
    private readonly IPromotionExcelAppService excel;
    private readonly IdentityUserManager users;
    private readonly ICurrentPrincipalAccessor principal;

    public PromotionListTests()
    {
        programs = GetRequiredService<IPromotionAppService>();
        excel = GetRequiredService<IPromotionExcelAppService>();
        users = GetRequiredService<IdentityUserManager>();
        principal = GetRequiredService<ICurrentPrincipalAccessor>();
    }

    [Fact]
    public async Task List_puts_newest_first_and_shows_who_created_and_who_last_changed()
    {
        using (principal.Change(await PrincipalAsync("admin")))
        {
            // Tạo theo thứ tự B, A, C: danh sách phải ra C, A, B (không còn theo mã).
            foreach (var code in new[] { "V17-LIST-B", "V17-LIST-A", "V17-LIST-C" })
                await programs.CreateAsync(Draft(code));
        }

        var fresh = (await programs.GetListAsync(new() { Search = "V17-LIST-" })).Items;
        Assert.Equal(["V17-LIST-C", "V17-LIST-A", "V17-LIST-B"], fresh.Select(x => x.Code));
        foreach (var row in fresh)
        {
            Assert.Equal("admin", row.CreatorName);
            // Chưa sửa lần nào: ngày sửa và người sửa để trống.
            Assert.Null(row.LastModificationTime);
            Assert.Null(row.LastModifierName);
            // Giờ máy (giờ địa phương), không phải giờ UTC.
            Assert.NotEqual(DateTimeKind.Utc, row.CreationTime.Kind);
            Assert.InRange(row.CreationTime, DateTime.Now.AddMinutes(-5), DateTime.Now.AddMinutes(1));
        }
        Assert.True(fresh[0].CreationTime >= fresh[1].CreationTime && fresh[1].CreationTime >= fresh[2].CreationTime);

        // Phân trang đi theo cùng thứ tự.
        var second = await programs.GetListAsync(new() { Search = "V17-LIST-", SkipCount = 1, MaxResultCount = 1 });
        Assert.Equal(3, second.TotalCount);
        Assert.Equal("V17-LIST-A", Assert.Single(second.Items).Code);

        // Toàn bộ danh sách: ba chương trình mới đứng trước dữ liệu mẫu; dữ liệu mẫu không rõ người tạo.
        var all = (await programs.GetListAsync(new() { MaxResultCount = 100 })).Items;
        Assert.Equal(["V17-LIST-C", "V17-LIST-A", "V17-LIST-B"], all.Take(3).Select(x => x.Code));
        var seeded = Assert.Single(all, x => x.Code == "TET27-COMBO");
        Assert.Null(seeded.CreatorName);
        Assert.NotEqual(default, seeded.CreationTime);

        // Người khác sửa A: A giữ chỗ cũ (xếp theo giờ tạo, không theo giờ sửa), hiện người sửa và giờ sửa.
        await CreateUserAsync("v17-sua");
        using (principal.Change(await PrincipalAsync("v17-sua")))
        {
            var program = await programs.GetAsync(fresh[1].Id);
            program.Description = "Đã sửa tên";
            await programs.UpdateAsync(program.Id, program);
        }
        var changed = (await programs.GetListAsync(new() { Search = "V17-LIST-" })).Items;
        Assert.Equal(["V17-LIST-C", "V17-LIST-A", "V17-LIST-B"], changed.Select(x => x.Code));
        var edited = changed[1];
        Assert.Equal(("admin", "v17-sua"), (edited.CreatorName, edited.LastModifierName));
        Assert.NotNull(edited.LastModificationTime);
        Assert.True(edited.LastModificationTime >= edited.CreationTime);
        Assert.All(new[] { changed[0], changed[2] }, x => Assert.Null(x.LastModifierName));

        // Tài khoản người sửa bị xoá: tên vẫn hiện ở dòng họ đã sửa.
        await WithUnitOfWorkAsync(async () =>
            (await users.DeleteAsync((await users.FindByNameAsync("v17-sua"))!)).CheckErrors());
        Assert.Equal("v17-sua", Assert.Single((await programs.GetListAsync(new() { Search = "V17-LIST-A" })).Items).LastModifierName);
    }

    [Fact]
    public async Task Excel_export_keeps_code_order_while_the_list_shows_newest_first()
    {
        using var culture = CultureHelper.Use("vi");
        using (principal.Change(await PrincipalAsync("admin")))
        {
            foreach (var code in new[] { "V17-XLS-B", "V17-XLS-A", "V17-XLS-C" })
                await programs.CreateAsync(Draft(code));
        }

        Assert.Equal(["V17-XLS-C", "V17-XLS-A", "V17-XLS-B"],
            (await programs.GetListAsync(new() { Search = "V17-XLS-" })).Items.Select(x => x.Code));
        using var export = await excel.ExportAsync(new() { Search = "V17-XLS-" });
        using var book = new XLWorkbook(export.GetStream());
        var codes = book.Worksheet("Chương trình").RowsUsed().Where(row => row.RowNumber() >= 4)
            .Select(row => row.Cell(2).GetString()).Where(code => code != "");
        Assert.Equal(["V17-XLS-A", "V17-XLS-B", "V17-XLS-C"], codes);
    }

    private static SavePromotionDto Draft(string code) => new()
    {
        Code = code, Description = "Chương trình thử danh sách", FromDate = DateOnly.FromDateTime(DateTime.Today),
        Breaks = [new() { Description = "Mức thử", BreakValue = 10, Discount = 5 }]
    };

    private Task CreateUserAsync(string username) => WithUnitOfWorkAsync(async () =>
        (await users.CreateAsync(new IdentityUser(Guid.NewGuid(), username, username + "@example.test"))).CheckErrors());

    private Task<ClaimsPrincipal> PrincipalAsync(string username) => WithUnitOfWorkAsync(async () =>
    {
        var user = await users.FindByNameAsync(username);
        Assert.NotNull(user);
        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(AbpClaimTypes.UserId, user.Id.ToString()),
            new Claim(AbpClaimTypes.UserName, user.UserName)
        ], "test"));
    });
}
