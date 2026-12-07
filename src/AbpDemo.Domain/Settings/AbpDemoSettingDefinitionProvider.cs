using Volo.Abp.Settings;

namespace AbpDemo.Settings;

public class AbpDemoSettingDefinitionProvider : SettingDefinitionProvider
{
    public const string SampleBudgetSeed = "AbpDemo.SamplePromotionBudgetSeed";
    public const string BudgetPermissionSeed = "AbpDemo.PromotionBudgetPermissionSeed";

    public override void Define(ISettingDefinitionContext context)
    {
        context.Add(new SettingDefinition(BudgetPermissionSeed, "0", isVisibleToClients: false));
        context.Add(new SettingDefinition(SampleBudgetSeed, "0", isVisibleToClients: false));
        context.GetOrNull("Abp.Localization.DefaultLanguage")!.DefaultValue = "vi";
    }
}
