using System.Threading.Tasks;
using AbpDemo.Localization;
using AbpDemo.Permissions;
using AbpDemo.MultiTenancy;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.UI.Navigation;
using Volo.Abp.SettingManagement.Blazor.Menus;
using Volo.Abp.TenantManagement.Blazor.Navigation;
using Volo.Abp.Identity.Blazor;
namespace AbpDemo.Blazor.Menus;
public class AbpDemoMenuContributor : IMenuContributor
{
    public async Task ConfigureMenuAsync(MenuConfigurationContext context)
    {
        if (context.Menu.Name == StandardMenus.Main)
        {
            await ConfigureMainMenuAsync(context);
        }
    }
    private Task ConfigureMainMenuAsync(MenuConfigurationContext context)
    {
        var l = context.GetLocalizer<AbpDemoResource>();

        context.Menu.Items.Insert(
            0,
            new ApplicationMenuItem(
                AbpDemoMenus.Home,
                l["Menu:Home"],
                "/",
                icon: "fas fa-home",
                order: 1
            )
        );

        context.Menu.AddItem(new ApplicationMenuItem(AbpDemoMenus.Promotions, l["Menu:Promotions"],
                icon: "fas fa-tags", order: 2)
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.PromotionPrograms, l["Menu:PromotionPrograms"],
                "/promotions", order: 1).RequirePermissions(AbpDemoPermissions.Promotions.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.PromotionSimulator, l["Menu:PromotionSimulator"],
                "/promotion-simulator", order: 2).RequirePermissions(AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.Simulate))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.SalesOrders, l["Menu:SalesOrders"],
                "/sales-orders", order: 3).RequirePermissions(AbpDemoPermissions.SalesOrders.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.PromotionApprovalSetup, l["Menu:PromotionApprovalSetup"],
                "/promotion-approval-setup", order: 4).RequirePermissions(AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.ApprovalSetup))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.PromotionBudgets, l["Menu:PromotionBudgets"],
                "/promotion-budgets", order: 5).RequirePermissions(AbpDemoPermissions.Promotions.Budgets)));

        //Administration
        var administration = context.Menu.GetAdministration();
        administration.Order = 6;

        if (MultiTenancyConsts.IsEnabled)
        {
            administration.SetSubItemOrder(TenantManagementMenuNames.GroupName, 1);
        }
        else
        {
            administration.TryRemoveMenuItem(TenantManagementMenuNames.GroupName);
        }
        administration.SetSubItemOrder(IdentityMenuNames.GroupName, 2);
        administration.SetSubItemOrder(SettingManagementMenus.GroupName, 3);
        return Task.CompletedTask;
    }
}
