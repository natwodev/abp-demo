using System;
using System.Security.Claims;
using System.Threading.Tasks;
using AbpDemo.Data;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Settings;
using Volo.Abp.Authorization;
using Volo.Abp.Data;
using Volo.Abp.Identity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;
using Volo.Abp.SettingManagement;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT4BudgetPermissions : TcT4AuthorizationTestBase
{
    private const string ManagerRole = "TruongPhongKD";
    private const string DirectorRole = "GiamDocKD";
    private const string EditorRole = "T4BudgetEditor";
    private const string View = AbpDemoPermissions.Promotions.Budgets;
    private const string Manage = AbpDemoPermissions.Promotions.BudgetsManage;
    private IPromotionBudgetAppService Budgets => GetRequiredService<IPromotionBudgetAppService>();
    private IPermissionManager Permissions => GetRequiredService<IPermissionManager>();
    private ISettingManager Settings => GetRequiredService<ISettingManager>();

    [Fact]
    public async Task T4_053_Seeded_manager_and_director_can_list_and_read_budget()
    {
        await AssertSeededViewerAsync("truongphong", ManagerRole);
        await AssertSeededViewerAsync("giamdoc", DirectorRole);
    }

    [Fact]
    public async Task T4_054_Viewer_cannot_save_budget()
    {
        var budget = await CreateAsync("T4-054");
        using var viewer = Principal.Change(await SeededViewerAsync("truongphong", ManagerRole));
        var input = NewBudget(budget.Budget.Code);
        input.Description = "T4 sửa với quyền xem";
        input.ConcurrencyStamp = budget.ConcurrencyStamp;

        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Budgets.UpdateAsync(budget.Budget.Id, input));

        Assert.Equal(budget.Budget.Description, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Description);
    }

    [Fact]
    public async Task T4_055_Viewer_cannot_complete_budget()
    {
        var budget = await CreateAsync("T4-055");
        using var viewer = Principal.Change(await SeededViewerAsync("giamdoc", DirectorRole));
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Budgets.CompleteAsync(budget.Budget.Id, new(budget.ConcurrencyStamp)));
        Assert.Equal(BudgetStatus.Open, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Status);
    }

    [Fact]
    public async Task T4_056_Viewer_cannot_reopen_budget()
    {
        var budget = await CreateAsync("T4-056", complete: true);
        using var viewer = Principal.Change(await SeededViewerAsync("truongphong", ManagerRole));
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Budgets.ReopenAsync(budget.Budget.Id, new(budget.ConcurrencyStamp)));
        Assert.Equal(BudgetStatus.Completed, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Status);
    }

    [Fact]
    public async Task T4_057_Viewer_cannot_delete_unused_budget()
    {
        var budget = await CreateAsync("T4-057");
        using var viewer = Principal.Change(await SeededViewerAsync("giamdoc", DirectorRole));
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Budgets.DeleteAsync(budget.Budget.Id, budget.ConcurrencyStamp));
        Assert.Equal(budget.Budget.Id, (await Budgets.GetAsync(budget.Budget.Id)).Budget.Id);
    }

    [Fact]
    public async Task T4_058_Promotion_view_without_budget_view_cannot_read_balance()
    {
        Guid id;
        using (Principal.Change(await SeededViewerAsync("truongphong", ManagerRole)))
            id = Assert.Single((await Budgets.GetListAsync(new() { Search = "NS-TIEN" })).Items).Id;
        const string promotionViewer = "T4PromotionViewer";
        await GrantAsync(promotionViewer, AbpDemoPermissions.Promotions.Default);
        using var viewer = AsRole(promotionViewer);

        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Budgets.GetAsync(id));
    }

    [Fact]
    public async Task T4_059_Upgrade_seeds_budget_view_only_for_existing_roles()
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var roles = GetRequiredService<IdentityRoleManager>();
            foreach (var role in new[] { ManagerRole, DirectorRole })
            {
                Assert.NotNull(await roles.FindByNameAsync(role));
                await Permissions.SetForRoleAsync(role, View, false);
            }
            await Settings.SetGlobalAsync(AbpDemoSettingDefinitionProvider.BudgetPermissionSeed, "0");
        });
        Assert.False(await HasGrantAsync(ManagerRole, View));
        Assert.False(await HasGrantAsync(DirectorRole, View));

        await GetRequiredService<PromotionApprovalSeedContributor>().SeedAsync(new DataSeedContext());

        foreach (var role in new[] { ManagerRole, DirectorRole })
        {
            Assert.True(await HasGrantAsync(role, View));
            Assert.False(await HasGrantAsync(role, Manage));
        }
    }

    [Fact]
    public async Task T4_060_Reseeding_preserves_revoked_director_budget_view()
    {
        Assert.True(await HasGrantAsync(DirectorRole, View));
        Assert.Equal("1", await Settings.GetOrNullGlobalAsync(AbpDemoSettingDefinitionProvider.BudgetPermissionSeed, false));
        await WithUnitOfWorkAsync(() => Permissions.SetForRoleAsync(DirectorRole, View, false));

        await GetRequiredService<PromotionApprovalSeedContributor>().SeedAsync(new DataSeedContext());

        Assert.False(await HasGrantAsync(DirectorRole, View));
    }

    private async Task AssertSeededViewerAsync(string username, string role)
    {
        using var viewer = Principal.Change(await SeededViewerAsync(username, role));
        Assert.False(await HasGrantAsync(role, Manage));
        var row = Assert.Single((await Budgets.GetListAsync(new() { Search = "NS-TIEN" })).Items);
        Assert.Equal("NS-TIEN", (await Budgets.GetAsync(row.Id)).Budget.Code);
    }

    private ICurrentPrincipalAccessor Principal => GetRequiredService<ICurrentPrincipalAccessor>();

    private async Task<ClaimsPrincipal> SeededViewerAsync(string username, string role)
    {
        var user = await WithUnitOfWorkAsync(async () =>
        {
            var users = GetRequiredService<IdentityUserManager>();
            var account = await users.FindByNameAsync(username);
            Assert.NotNull(account);
            Assert.True(await users.IsInRoleAsync(account, role));
            return account;
        });
        return new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(AbpClaimTypes.UserId, user.Id.ToString()),
            new Claim(AbpClaimTypes.UserName, user.UserName),
            new Claim(AbpClaimTypes.Role, role)
        ], "T4"));
    }

    private Task<bool> HasGrantAsync(string role, string permission) => WithUnitOfWorkAsync(async () =>
        (await Permissions.GetAsync(permission, "R", role)).IsGranted);

    private async Task<PromotionBudgetDetailDto> CreateAsync(string code, bool complete = false)
    {
        await GrantAsync(EditorRole, View, Manage);
        using var editor = AsRole(EditorRole);
        var budget = await Budgets.CreateAsync(NewBudget(code));
        return complete ? await Budgets.CompleteAsync(budget.Budget.Id, new(budget.ConcurrencyStamp)) : budget;
    }

    private static SavePromotionBudgetDto NewBudget(string code) => new()
    {
        Code = code,
        Description = "Quỹ thử quyền T4",
        AllocateTo = BudgetAllocationTarget.Company,
        ApplyFor = BudgetUnit.Portion,
        FromDate = new(2026, 12, 1),
        ToDate = new(2026, 12, 31),
        Total = 100
    };
}
