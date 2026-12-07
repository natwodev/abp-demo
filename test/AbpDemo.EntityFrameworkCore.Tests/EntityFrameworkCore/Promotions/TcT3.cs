using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Volo.Abp;
using Volo.Abp.Auditing;
using Volo.Abp.Authorization;
using Volo.Abp.Authorization.Permissions;
using Volo.Abp.Data;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Modularity;
using Volo.Abp.PermissionManagement;
using Volo.Abp.Security.Claims;
using Volo.Abp.Timing;
using Volo.Abp.Uow;
using Xunit;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace AbpDemo.EntityFrameworkCore.Promotions;

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT3TestModule : AbpModule
{
    public override void PostConfigureServices(ServiceConfigurationContext context)
    {
        context.Services.RemoveAll<Microsoft.AspNetCore.Authorization.IAuthorizationService>();
        context.Services.AddTransient<Microsoft.AspNetCore.Authorization.IAuthorizationService, AbpAuthorizationService>();
        context.Services.RemoveAll<IAbpAuthorizationService>();
        context.Services.AddTransient<IAbpAuthorizationService, AbpAuthorizationService>();
        context.Services.RemoveAll<IMethodInvocationAuthorizationService>();
        context.Services.AddTransient<IMethodInvocationAuthorizationService, MethodInvocationAuthorizationService>();
        context.Services.RemoveAll<IPermissionChecker>();
        context.Services.AddTransient<IPermissionChecker, PermissionChecker>();
        context.Services.RemoveAll<IUnitOfWorkManager>();
        context.Services.AddTransient<IUnitOfWorkManager, UnitOfWorkManager>();
        // Keep implicit, read-only authorization work from taking SQLite's writer lock
        // before an application service opens its own explicit transaction.
        PostConfigure<AbpUnitOfWorkDefaultOptions>(options => options.TransactionBehavior = UnitOfWorkTransactionBehavior.Disabled);
        // ABP's audit log store can open a second write while a failed command still owns SQLite's writer lock.
        Configure<AbpAuditingOptions>(options => options.IsEnabled = false);
        PostConfigure<AbpDbConnectionOptions>(options =>
        {
            var connection = new SqliteConnectionStringBuilder(options.ConnectionStrings.Default) { DefaultTimeout = 10 };
            options.ConnectionStrings.Default = connection.ToString();
        });
        context.Services.RemoveAll<IClock>();
        context.Services.AddSingleton<IClock, FixedClock>();
    }

    private sealed class FixedClock : IClock
    {
        public DateTime Now => new(2026, 12, 7, 9, 0, 0, Kind);
        public DateTimeKind Kind => DateTimeKind.Unspecified;
        public bool SupportsMultipleTimezone => false;
        public DateTime Normalize(DateTime dateTime) => dateTime;
        public DateTime ConvertToUserTime(DateTime utcDateTime) => utcDateTime;
        public DateTimeOffset ConvertToUserTime(DateTimeOffset dateTimeOffset) => dateTimeOffset;
        public DateTime ConvertToUtc(DateTime dateTime) => dateTime;
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public partial class TcT3 : AbpDemoTestBase<TcT3TestModule>
{
    private const string ManagerRole = "TruongPhongKD";
    private const string DirectorRole = "GiamDocKD";
    private static readonly DateOnly TestDate = new(2026, 12, 7);
    private static readonly PromotionApprovalLevelDto[] SeedLevels =
    [
        new(1, "Trưởng phòng", ManagerRole, true),
        new(2, "Giám đốc", DirectorRole, true)
    ];

    private IPromotionAppService Programs => GetRequiredService<IPromotionAppService>();
    private IPromotionApprovalSetupAppService Setup => GetRequiredService<IPromotionApprovalSetupAppService>();
    private IPromotionExcelAppService Excel => GetRequiredService<IPromotionExcelAppService>();
    private IPromotionImageAppService Images => GetRequiredService<IPromotionImageAppService>();
    private IPromotionLookupAppService Lookups => GetRequiredService<IPromotionLookupAppService>();
    private ISalesOrderAppService Orders => GetRequiredService<ISalesOrderAppService>();
    private IdentityUserManager Users => GetRequiredService<IdentityUserManager>();
    private ICurrentPrincipalAccessor Principal => GetRequiredService<ICurrentPrincipalAccessor>();

    private Task<ClaimsPrincipal> GetPrincipalAsync(string username = "admin") =>
        WithUnitOfWorkAsync(async () =>
        {
            var user = await Users.FindByNameAsync(username);
            Assert.NotNull(user);
            var claims = (await Users.GetRolesAsync(user)).Select(role => new Claim(AbpClaimTypes.Role, role))
                .Prepend(new Claim(AbpClaimTypes.UserName, user.UserName))
                .Prepend(new Claim(AbpClaimTypes.UserId, user.Id.ToString()));
            return new ClaimsPrincipal(new ClaimsIdentity(claims, "T3"));
        });

    private async Task CreateActorAsync(string username, string? role = null, params string[] extraPermissions)
    {
        await WithUnitOfWorkAsync(async () =>
        {
            var user = new IdentityUser(Guid.NewGuid(), username, username + "@example.test");
            (await Users.CreateAsync(user)).CheckErrors();
            if (role is not null)
                (await Users.AddToRoleAsync(user, role)).CheckErrors();
            var manager = GetRequiredService<IPermissionManager>();
            foreach (var permission in extraPermissions.Prepend(AbpDemoPermissions.Promotions.Default))
                await manager.SetForUserAsync(user.Id, permission, true);
        });
    }

    private async Task VerifyPermissionAsync(string permission, bool expected) =>
        Assert.Equal(expected, await GetRequiredService<IPermissionChecker>().IsGrantedAsync(permission));

    private IRepository<TEntity, Guid> Repository<TEntity>() where TEntity : class, Volo.Abp.Domain.Entities.IEntity<Guid> =>
        GetRequiredService<IRepository<TEntity, Guid>>();

    private static SavePromotionDto Draft(string code) => new()
    {
        Code = code.ToUpperInvariant(),
        Description = "Chương trình thử T3",
        FromDate = TestDate,
        Breaks = [new() { Description = "Mức thử", BreakValue = 350_000, Discount = 30_000 }]
    };

    private async Task<PromotionDto> FindProgramAsync(string code) =>
        await Programs.GetAsync(Assert.Single((await Programs.GetListAsync(new() { Search = code })).Items,
            x => x.Code == code).Id);

    private async Task<PromotionDto> DuplicateComboAsync(string code)
    {
        var original = await FindProgramAsync("TET27-COMBO");
        var draft = await Programs.GetDuplicateAsync(original.Id);
        draft.Code = code.ToUpperInvariant();
        return await Programs.CreateAsync(draft);
    }

    private static PromotionVersionDto Version(PromotionDto program) => new(program.ConcurrencyStamp!);

    private static PromotionDecisionDto Decision(PromotionDto program, string? comment = null)
    {
        var approval = program.Approval!;
        var step = Assert.Single(approval.Steps,
            x => x.SubmissionNo == approval.SubmissionNo && x.Status == PromotionApprovalStatus.Pending);
        return new(program.ConcurrencyStamp!, step.SubmissionNo, step.Order, comment);
    }

    private async Task<PromotionDto> SubmitComboAsync(string code)
    {
        var draft = await DuplicateComboAsync(code);
        return await Programs.SubmitAsync(draft.Id, Version(draft));
    }

    private async Task<PromotionDto> ApproveAsAsync(PromotionDto program, string user)
    {
        using var actor = Principal.Change(await GetPrincipalAsync(user));
        return await Programs.ApproveAsync(program.Id, Decision(program));
    }

    private async Task<PromotionDto> RejectAsAsync(PromotionDto program, string user, string reason)
    {
        using var actor = Principal.Change(await GetPrincipalAsync(user));
        return await Programs.RejectAsync(program.Id, Decision(program, reason));
    }

    private async Task<PromotionDto> MoveToAsync(PromotionDto draft, PromotionStatus status)
    {
        if (status == PromotionStatus.Open)
            return draft;
        var pending = await Programs.SubmitAsync(draft.Id, Version(draft));
        if (status == PromotionStatus.PendingApproval)
            return pending;
        if (status == PromotionStatus.Rejected)
            return await RejectAsAsync(pending, "truongphong", "Cần rà soát");
        var advanced = await ApproveAsAsync(pending, "truongphong");
        var completed = await ApproveAsAsync(advanced, "giamdoc");
        if (status == PromotionStatus.Completed)
            return completed;
        return await Programs.CancelAsync(completed.Id, Version(completed));
    }

    private async Task<PromotionDto> AssertStepsAsync(Guid id, PromotionStatus status, params PromotionApprovalStatus[] steps)
    {
        var program = await Programs.GetAsync(id);
        Assert.Equal(status, program.Status);
        Assert.Equal(steps, program.Approval!.Steps.Where(x => x.SubmissionNo == program.Approval.SubmissionNo)
            .OrderBy(x => x.Order).Select(x => x.Status));
        return program;
    }

}
