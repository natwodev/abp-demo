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

        context.Menu.AddItem(new ApplicationMenuItem(AbpDemoMenus.Catalog, l["Menu:Catalog"],
                icon: "fas fa-folder-open", order: 3)
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.OrderTypes, l["Menu:OrderTypes"],
                "/catalog/order-types", order: 1).RequirePermissions(AbpDemoPermissions.OrderTypes.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.Distributors, l["Menu:Distributors"],
                "/catalog/distributors", order: 2).RequirePermissions(AbpDemoPermissions.Distributors.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.Customers, l["Menu:Customers"],
                "/catalog/customers", order: 3).RequirePermissions(AbpDemoPermissions.Customers.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.Numberings, l["Menu:Numberings"],
                "/catalog/numberings", order: 4).RequirePermissions(AbpDemoPermissions.Numberings.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.ProductHierarchies, l["Menu:ProductHierarchies"],
                "/catalog/product-hierarchy", order: 5).RequirePermissions(AbpDemoPermissions.ProductHierarchies.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.UnitsOfMeasure, l["Menu:UnitsOfMeasure"],
                "/catalog/uoms", order: 6).RequirePermissions(AbpDemoPermissions.UnitsOfMeasure.Default))
            .AddItem(new ApplicationMenuItem(AbpDemoMenus.Products, l["Menu:Products"],
                "/catalog/products", order: 7).RequirePermissions(AbpDemoPermissions.Products.Default)));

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
