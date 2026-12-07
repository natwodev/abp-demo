using Volo.Abp.Settings;

namespace AbpDemo.Settings;

public class AbpDemoSettingDefinitionProvider : SettingDefinitionProvider
{
    public override void Define(ISettingDefinitionContext context)
    {
        context.GetOrNull("Abp.Localization.DefaultLanguage")!.DefaultValue = "vi";
    }
}
