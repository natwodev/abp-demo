using AbpDemo.Localization;
using Volo.Abp.AspNetCore.Components;

namespace AbpDemo.Blazor;

public abstract class AbpDemoComponentBase : AbpComponentBase
{
    protected AbpDemoComponentBase()
    {
        LocalizationResource = typeof(AbpDemoResource);
    }
}
