using System.Linq;
using System.Threading.Tasks;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

/// <summary>
/// V17: danh sách CTKM xếp mới tạo lên đầu, cùng giờ tạo thì theo mã. Bộ T3 dùng đồng hồ cố định (07/12/2026 09:00)
/// nên mọi chương trình tạo trong bài có cùng giờ tạo.
/// </summary>
public partial class TcT3
{
    [Fact]
    public async Task V17_001_Programs_created_at_the_same_moment_are_listed_by_code_on_every_page()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        foreach (var code in new[] { "V17-TIE-B", "V17-TIE-C", "V17-TIE-A" })
            await Programs.CreateAsync(Draft(code));

        var rows = (await Programs.GetListAsync(new() { Search = "V17-TIE-" })).Items;
        Assert.Equal(["V17-TIE-A", "V17-TIE-B", "V17-TIE-C"], rows.Select(x => x.Code));
        Assert.All(rows, x => Assert.Equal(new System.DateTime(2026, 12, 7, 9, 0, 0), x.CreationTime));
        Assert.All(rows, x => Assert.Equal("admin", x.CreatorName));

        for (var skip = 0; skip < 3; skip++)
        {
            var page = await Programs.GetListAsync(new() { Search = "V17-TIE-", SkipCount = skip, MaxResultCount = 1 });
            Assert.Equal(rows[skip].Code, Assert.Single(page.Items).Code);
        }
    }
}
