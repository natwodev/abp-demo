using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp;
using Volo.Abp.AspNetCore.ExceptionHandling;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Identity;
using Volo.Abp.Localization;
using Volo.Abp.Modularity;
using Volo.Abp.Security.Claims;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT1AuthorizationModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        // Re-enable ABP policy and grant checks for this test module.
        context.Services.RemoveAll<IMethodInvocationAuthorizationService>();
        context.Services.AddTransient<IMethodInvocationAuthorizationService, MethodInvocationAuthorizationService>();
        context.Services.RemoveAll<IPermissionChecker>();
        context.Services.AddTransient<IPermissionChecker, PermissionChecker>();
        context.Services.RemoveAll<IAuthorizationService>();
        context.Services.RemoveAll<IAbpAuthorizationService>();
        context.Services.AddTransient<AbpAuthorizationService>();
        context.Services.AddTransient<IAuthorizationService>(services => services.GetRequiredService<AbpAuthorizationService>());
        context.Services.AddTransient<IAbpAuthorizationService>(services => services.GetRequiredService<AbpAuthorizationService>());

        // Supply per-session fixture grants to the real ABP permission checker and policy handlers.
        context.Services.AddTransient<TcT1PermissionValueProvider>();
        Configure<AbpPermissionOptions>(options =>
        {
            options.ValueProviders.Clear();
            options.ValueProviders.Add<TcT1PermissionValueProvider>();
        });
    }
}

internal sealed class TcT1PermissionValueProvider : IPermissionValueProvider
{
    internal const string GrantClaim = "TcT1.Permission";
    public string Name => "TcT1";

    public Task<PermissionGrantResult> CheckAsync(PermissionValueCheckContext context) =>
        Task.FromResult(Check(context.Principal, context.Permission.Name));

    public Task<MultiplePermissionGrantResult> CheckAsync(PermissionValuesCheckContext context)
    {
        var result = new MultiplePermissionGrantResult();
        foreach (var permission in context.Permissions)
            result.Result[permission.Name] = Check(context.Principal, permission.Name);
        return Task.FromResult(result);
    }

    private static PermissionGrantResult Check(ClaimsPrincipal? principal, string permission) =>
        principal?.HasClaim(GrantClaim, permission) == true ? PermissionGrantResult.Granted : PermissionGrantResult.Undefined;
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT1AuthorizationTests : AbpDemoTestBase<TcT1AuthorizationModule>
{
    private static readonly string[] PromotionPermissions =
    [
        AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.Create, AbpDemoPermissions.Promotions.Update,
        AbpDemoPermissions.Promotions.Delete, AbpDemoPermissions.Promotions.Duplicate, AbpDemoPermissions.Promotions.Complete,
        AbpDemoPermissions.Promotions.Cancel, AbpDemoPermissions.Promotions.Comment, AbpDemoPermissions.Promotions.Presets,
        AbpDemoPermissions.Promotions.ApprovalSetup
    ];

    private IPromotionAppService Programs => GetRequiredService<IPromotionAppService>();
    private ICurrentPrincipalAccessor Principal => GetRequiredService<ICurrentPrincipalAccessor>();

    [Theory]
    [InlineData("T1-119", false)]
    [InlineData("T1-120", true)]
    public async Task Preset_visibility_matches_its_sharing_setting(string tc, bool shared)
    {
        var owner = await UserAsync("admin", [AbpDemoPermissions.Promotions.Default, AbpDemoPermissions.Promotions.Presets]);
        var reader = await UserAsync("truongphong", [AbpDemoPermissions.Promotions.Default]);
        PromotionPresetDto saved;
        using (Principal.Change(owner))
            saved = await Programs.CreatePresetAsync(Preset(tc, shared));
        using (Principal.Change(reader))
        {
            var matches = (await Programs.GetPresetsAsync()).Where(x => x.Name == tc).ToArray();
            if (shared)
                Assert.Equal(saved.Id, Assert.Single(matches).Id);
            else
                Assert.Empty(matches);
        }
        using (Principal.Change(owner))
            Assert.Equal(saved.Id, Assert.Single(await Programs.GetPresetsAsync(), x => x.Name == tc).Id);
    }

    [Theory]
    [InlineData("T1-121", 0)]
    [InlineData("T1-124", 129)]
    public async Task Invalid_preset_name_reports_required_name_and_length_limit(string tc, int length)
    {
        using var culture = CultureHelper.Use("vi");
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var before = (await Programs.GetPresetsAsync()).Select(x => x.Id).OrderBy(x => x).ToArray();
        var name = length == 0 ? "   " : new string('ấ', length);

        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.CreatePresetAsync(Preset(tc) with { Name = name }));

        Assert.Equal(PromotionErrorCodes.PromotionPresetInvalid, error.Code);
        Assert.Equal(before, (await Programs.GetPresetsAsync()).Select(x => x.Id).OrderBy(x => x));
        var message = GetRequiredService<IExceptionToErrorInfoConverter>().Convert(error, _ => { }).Message;
        Assert.NotNull(message);
        Assert.Contains("128", message, StringComparison.Ordinal);
        Assert.True(message.Contains("bắt buộc", StringComparison.OrdinalIgnoreCase)
            || message.Contains("phải nhập", StringComparison.OrdinalIgnoreCase)
            || message.Contains("không được để trống", StringComparison.OrdinalIgnoreCase), message);
    }

    [Theory]
    [InlineData("T1-122", 127)]
    [InlineData("T1-123", 128)]
    public async Task Preset_name_round_trips(string tc, int length)
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var name = new string('ấ', length);
        var saved = await Programs.CreatePresetAsync(Preset(tc) with { Name = name });
        Assert.Equal(name, Assert.Single(await Programs.GetPresetsAsync(), x => x.Id == saved.Id).Name);
    }

    [Fact]
    public async Task T1_128_User_with_preset_permission_cannot_delete_someone_elses_private_preset()
    {
        var owner = await UserAsync("admin", PromotionPermissions);
        var other = await UserAsync("truongphong", PromotionPermissions);
        using var caller = Principal.Change(owner);
        var preset = await Programs.CreatePresetAsync(Preset("T1-128"));

        using (Principal.Change(other))
        {
            Assert.True(await GetRequiredService<IPermissionChecker>().IsGrantedAsync(AbpDemoPermissions.Promotions.Presets));
            var error = await Record.ExceptionAsync(() => Programs.DeletePresetAsync(preset.Id));
            Assert.True(error is EntityNotFoundException or AbpAuthorizationException, error?.ToString());
        }
        Assert.Equal(preset.Id, Assert.Single(await Programs.GetPresetsAsync(), x => x.Name == preset.Name).Id);
    }

    [Fact]
    public async Task T1_245_Create_without_permission_is_rejected()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-245-OPEN"));
        var draft = TcT1PromotionTests.Draft("T1-245");
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Create, () => Programs.CreateAsync(draft));
        Assert.DoesNotContain((await Programs.GetListAsync(new() { Search = draft.Code })).Items, x => x.Code == draft.Code);
    }

    [Fact]
    public async Task T1_246_Update_without_permission_keeps_the_name()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var saved = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-246"));
        var original = saved.Description;
        saved.Description = "Tên thay đổi khi thiếu quyền";
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Update, () => Programs.UpdateAsync(saved.Id, saved));
        Assert.Equal(original, (await Programs.GetAsync(saved.Id)).Description);
    }

    [Fact]
    public async Task T1_247_Delete_without_permission_keeps_the_program()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var saved = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-247"));
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Delete,
            () => Programs.DeleteAsync(saved.Id, saved.ConcurrencyStamp!));
        Assert.Equal(saved.Code, (await Programs.GetAsync(saved.Id)).Code);
    }

    [Fact]
    public async Task T1_248_Duplicate_without_permission_does_not_return_a_draft()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var saved = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-248"));
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Duplicate, () => Programs.GetDuplicateAsync(saved.Id));
    }

    [Fact]
    public async Task T1_249_Complete_without_permission_keeps_the_program_open()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        await GetRequiredService<IPromotionApprovalSetupAppService>().UpdateLevelsAsync(new([]));
        var saved = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-249"));
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Complete,
            () => Programs.CompleteAsync(saved.Id, new(saved.ConcurrencyStamp!)));
        Assert.Equal(PromotionStatus.Open, (await Programs.GetAsync(saved.Id)).Status);
    }

    [Fact]
    public async Task T1_250_Cancel_without_permission_keeps_the_program_completed()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        await GetRequiredService<IPromotionApprovalSetupAppService>().UpdateLevelsAsync(new([]));
        var draft = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-250"));
        var completed = await Programs.CompleteAsync(draft.Id, new(draft.ConcurrencyStamp!));
        Assert.Equal(PromotionStatus.Completed, completed.Status);
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Cancel,
            () => Programs.CancelAsync(completed.Id, new(completed.ConcurrencyStamp!)));
        Assert.Equal(PromotionStatus.Completed, (await Programs.GetAsync(completed.Id)).Status);
    }

    [Fact]
    public async Task T1_251_Create_preset_without_permission_creates_no_preset()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var input = Preset("T1-251", shared: true);
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Presets, () => Programs.CreatePresetAsync(input));
        Assert.DoesNotContain(await Programs.GetPresetsAsync(), x => x.Name == input.Name);
    }

    [Fact]
    public async Task T1_252_Deleting_own_preset_after_revocation_is_rejected()
    {
        const string permission = AbpDemoPermissions.Promotions.Presets;
        var owner = await UserAsync("truongphong", PromotionPermissions);
        using var caller = Principal.Change(owner);
        var preset = await Programs.CreatePresetAsync(Preset("T1-252"));
        var revoked = await UserAsync("truongphong", PromotionPermissions.Where(x => x != permission));
        using (Principal.Change(revoked))
        {
            Assert.False(await GetRequiredService<IPermissionChecker>().IsGrantedAsync(permission));
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.DeletePresetAsync(preset.Id));
        }

        Assert.Equal(preset.Id, Assert.Single(await Programs.GetPresetsAsync(), x => x.Name == preset.Name).Id);
    }

    [Fact]
    public async Task T1_253_Comment_without_permission_creates_no_comment()
    {
        using var caller = Principal.Change(await UserAsync("admin", PromotionPermissions));
        var program = await Programs.CreateAsync(TcT1PromotionTests.Draft("T1-253"));
        await RejectWithoutPermissionAsync(AbpDemoPermissions.Promotions.Comment,
            () => Programs.AddCommentAsync(program.Id, new("Bình luận có nội dung hợp lệ")));
        Assert.Empty(await Programs.GetCommentsAsync(program.Id));
    }

    private async Task RejectWithoutPermissionAsync(string missing, Func<Task> action)
    {
        using var caller = Principal.Change(await UserAsync("truongphong", PromotionPermissions.Where(x => x != missing)));
        Assert.True(await GetRequiredService<IPermissionChecker>().IsGrantedAsync(AbpDemoPermissions.Promotions.Default));
        Assert.False(await GetRequiredService<IPermissionChecker>().IsGrantedAsync(missing));
        await Assert.ThrowsAsync<AbpAuthorizationException>(action);
    }

    private async Task<ClaimsPrincipal> UserAsync(string name, IEnumerable<string> grants)
    {
        var user = await GetRequiredService<IdentityUserManager>().FindByNameAsync(name);
        Assert.NotNull(user);
        var claims = new[] { new Claim(AbpClaimTypes.UserId, user.Id.ToString()), new Claim(AbpClaimTypes.UserName, user.UserName) }
            .Concat(grants.Select(permission => new Claim(TcT1PermissionValueProvider.GrantClaim, permission)));
        return new(new ClaimsIdentity(claims, "T1"));
    }

    private static SavePromotionPresetDto Preset(string name, bool shared = false) =>
        new(name, null, PromotionType.D, TcT1PromotionTests.Draft(name).RuleTreeJson, shared);
}
