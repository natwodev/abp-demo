using System;
using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT4AuthorizationModule : AbpModule
{
    public override void PostConfigureServices(ServiceConfigurationContext context)
    {
        var services = context.Services;
        services.RemoveAll<IAuthorizationService>();
        services.RemoveAll<IAbpAuthorizationService>();
        services.RemoveAll<IMethodInvocationAuthorizationService>();
        services.RemoveAll<IPermissionChecker>();
        services.AddTransient<IAbpAuthorizationService, AbpAuthorizationService>();
        services.AddTransient<IAuthorizationService>(provider => provider.GetRequiredService<IAbpAuthorizationService>());
        services.AddTransient<IMethodInvocationAuthorizationService, MethodInvocationAuthorizationService>();
        services.AddTransient<IPermissionChecker, PermissionChecker>();
    }
}

public abstract class TcT4AuthorizationTestBase : AbpDemoTestBase<TcT4AuthorizationModule>
{
    protected IDisposable AsRole(string role) => GetRequiredService<ICurrentPrincipalAccessor>().Change(
        new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(AbpClaimTypes.UserId, Guid.NewGuid().ToString()),
            new Claim(AbpClaimTypes.UserName, role),
            new Claim(AbpClaimTypes.Role, role)
        ], "T4")));

    protected Task GrantAsync(string role, params string[] permissions) => WithUnitOfWorkAsync(async () =>
    {
        var manager = GetRequiredService<IPermissionManager>();
        foreach (var permission in permissions)
            await manager.SetForRoleAsync(role, permission, true);
    });
}
