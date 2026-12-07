using System;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Settings;
using Volo.Abp.SettingManagement;
using Microsoft.AspNetCore.Identity;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Guids;
using Volo.Abp.Identity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Uow;
using IdentityRole = Volo.Abp.Identity.IdentityRole;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace AbpDemo.Data;

public class PromotionApprovalSeedContributor(IdentityRoleManager roles, IdentityUserManager users,
    IPermissionManager permissions, IRepository<PromotionApprovalLevel, Guid> levels, IGuidGenerator ids, ISettingManager settings)
    : IDataSeedContributor, ITransientDependency
{
    [UnitOfWork(true)]
    public virtual async Task SeedAsync(DataSeedContext context)
    {
        if (context.TenantId.HasValue)
            return;
        const string managerRole = "TruongPhongKD";
        const string directorRole = "GiamDocKD";
        var firstInstall = await roles.FindByNameAsync(managerRole) is null && await roles.FindByNameAsync(directorRole) is null;
        await SeedRoleAsync(managerRole, "truongphong");
        await SeedRoleAsync(directorRole, "giamdoc");
        if (await settings.GetOrNullGlobalAsync(AbpDemoSettingDefinitionProvider.BudgetPermissionSeed, false) != "1")
        {
            foreach (var role in new[] { managerRole, directorRole })
                await permissions.SetForRoleAsync(role, AbpDemoPermissions.Promotions.Budgets, true);
            await settings.SetGlobalAsync(AbpDemoSettingDefinitionProvider.BudgetPermissionSeed, "1");
        }
        if (!firstInstall)
            return;

        if (!await levels.AnyAsync())
        {
            await levels.InsertAsync(new(ids.Create()) { Order = 1, Name = "Trưởng phòng", RoleName = managerRole, AllowSelfApproval = true });
            await levels.InsertAsync(new(ids.Create()) { Order = 2, Name = "Giám đốc", RoleName = directorRole, AllowSelfApproval = true });
        }
        if (await users.FindByNameAsync("admin") is { } admin)
            (await users.AddToRolesAsync(admin, [managerRole, directorRole])).CheckErrors();
    }

    private async Task SeedRoleAsync(string name, string userName)
    {
        if (await roles.FindByNameAsync(name) is null)
        {
            (await roles.CreateAsync(new IdentityRole(ids.Create(), name))).CheckErrors();
            foreach (var permission in new[] { AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.Approve,
                AbpDemoPermissions.Promotions.Comment, AbpDemoPermissions.Promotions.Export, AbpDemoPermissions.Promotions.Simulate })
                await permissions.SetForRoleAsync(name, permission, true);
        }

        if (await users.FindByNameAsync(userName) is not null)
            return;
        var user = new IdentityUser(ids.Create(), userName, userName + "@abpdemo.local");
        (await users.CreateAsync(user, "1q2w3E*")).CheckErrors();
        (await users.AddToRoleAsync(user, name)).CheckErrors();
    }
}
