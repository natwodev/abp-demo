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

        foreach (var (view, create, update, delete) in new[]
        {
            (AbpDemoPermissions.Numberings.Default, AbpDemoPermissions.Numberings.Create,
                AbpDemoPermissions.Numberings.Update, AbpDemoPermissions.Numberings.Delete),
            (AbpDemoPermissions.OrderTypes.Default, AbpDemoPermissions.OrderTypes.Create,
                AbpDemoPermissions.OrderTypes.Update, AbpDemoPermissions.OrderTypes.Delete),
            (AbpDemoPermissions.Distributors.Default, AbpDemoPermissions.Distributors.Create,
                AbpDemoPermissions.Distributors.Update, AbpDemoPermissions.Distributors.Delete),
            (AbpDemoPermissions.Customers.Default, AbpDemoPermissions.Customers.Create,
                AbpDemoPermissions.Customers.Update, AbpDemoPermissions.Customers.Delete),
            (AbpDemoPermissions.ProductHierarchies.Default, AbpDemoPermissions.ProductHierarchies.Create,
                AbpDemoPermissions.ProductHierarchies.Update, AbpDemoPermissions.ProductHierarchies.Delete),
            (AbpDemoPermissions.UnitsOfMeasure.Default, AbpDemoPermissions.UnitsOfMeasure.Create,
                AbpDemoPermissions.UnitsOfMeasure.Update, AbpDemoPermissions.UnitsOfMeasure.Delete),
            (AbpDemoPermissions.Products.Default, AbpDemoPermissions.Products.Create,
                AbpDemoPermissions.Products.Update, AbpDemoPermissions.Products.Delete)
        })
        {
            var catalog = group.AddPermission(view, L("Permission:" + view));
            foreach (var action in new[] { create, update, delete })
                catalog.AddChild(action, L("Permission:" + action));
        }
    }

    private static LocalizableString L(string name) => LocalizableString.Create<AbpDemoResource>(name);
}
