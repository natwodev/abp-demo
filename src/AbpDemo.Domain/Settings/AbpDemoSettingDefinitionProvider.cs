using Volo.Abp.Settings;

namespace AbpDemo.Settings;

public class AbpDemoSettingDefinitionProvider : SettingDefinitionProvider
{
    public const string SampleBudgetSeed = "AbpDemo.SamplePromotionBudgetSeed";
    public const string BudgetPermissionSeed = "AbpDemo.PromotionBudgetPermissionSeed";
    public const string SampleDistributorSeed = "AbpDemo.SampleDistributorSeed";
    public const string SampleOrderTypeSeed = "AbpDemo.SampleOrderTypeSeed";
    public const string SampleNumberingSeed = "AbpDemo.SampleNumberingSeed";
    public const string SampleProductHierarchySeed = "AbpDemo.SampleProductHierarchySeed";

    public override void Define(ISettingDefinitionContext context)
    {
        context.Add(new SettingDefinition(BudgetPermissionSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleBudgetSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleDistributorSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleOrderTypeSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleNumberingSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleProductHierarchySeed, "0", isVisibleToClients: false));
        context.GetOrNull("Abp.Localization.DefaultLanguage")!.DefaultValue = "vi";
    }
}
