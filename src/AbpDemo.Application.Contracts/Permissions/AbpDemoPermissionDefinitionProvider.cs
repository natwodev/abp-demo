using AbpDemo.Localization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Localization;

namespace AbpDemo.Permissions;

public class AbpDemoPermissionDefinitionProvider : PermissionDefinitionProvider
{
    public override void Define(IPermissionDefinitionContext context)
    {
        var group = context.AddGroup(AbpDemoPermissions.GroupName, L("Permission:AbpDemo"));
        var promotions = group.AddPermission(AbpDemoPermissions.Promotions.Default, L("Permission:Promotions"));
        foreach (var action in new[]
        {
            AbpDemoPermissions.Promotions.Create, AbpDemoPermissions.Promotions.Update, AbpDemoPermissions.Promotions.Delete,
            AbpDemoPermissions.Promotions.Complete, AbpDemoPermissions.Promotions.Cancel, AbpDemoPermissions.Promotions.Duplicate,
            AbpDemoPermissions.Promotions.Presets, AbpDemoPermissions.Promotions.Comment, AbpDemoPermissions.Promotions.Simulate,
            AbpDemoPermissions.Promotions.Approve, AbpDemoPermissions.Promotions.ApprovalSetup,
            AbpDemoPermissions.Promotions.Import, AbpDemoPermissions.Promotions.Export
        })
            promotions.AddChild(action, L("Permission:" + action));

        var budgets = group.AddPermission(AbpDemoPermissions.Promotions.Budgets, L("Permission:Promotions.Budgets"));
        budgets.AddChild(AbpDemoPermissions.Promotions.BudgetsManage, L("Permission:Promotions.BudgetsManage"));

        var orders = group.AddPermission(AbpDemoPermissions.SalesOrders.Default, L("Permission:SalesOrders"));
        orders.AddChild(AbpDemoPermissions.SalesOrders.Create, L("Permission:" + AbpDemoPermissions.SalesOrders.Create));
        orders.AddChild(AbpDemoPermissions.SalesOrders.Confirm, L("Permission:" + AbpDemoPermissions.SalesOrders.Confirm));
        orders.AddChild(AbpDemoPermissions.SalesOrders.Cancel, L("Permission:" + AbpDemoPermissions.SalesOrders.Cancel));
    }

    private static LocalizableString L(string name) => LocalizableString.Create<AbpDemoResource>(name);
}
