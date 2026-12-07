using System.Threading.Tasks;
using AbpDemo.Promotions;
using Volo.Abp.Authorization;
using Volo.Abp.PermissionManagement;
using Xunit;
using Permission = AbpDemo.Permissions.AbpDemoPermissions.Promotions;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Theory]
    [InlineData("T3-060", false)]
    [InlineData("T3-061", true)]
    public async Task T3_Submitter_cannot_decide_when_self_approval_is_disabled(string tc, bool reject)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await VerifyPermissionAsync(Permission.Approve, true);
        await Setup.UpdateLevelsAsync(new([SeedLevels[0] with { AllowSelfApproval = false }, SeedLevels[1]]));
        var submitted = await SubmitComboAsync(tc);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => reject
            ? Programs.RejectAsync(submitted.Id, Decision(submitted, "Rà soát lại"))
            : Programs.ApproveAsync(submitted.Id, Decision(submitted)));

        var saved = await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Null(saved.Approval!.Steps[0].Comment);
    }

    [Fact]
    public async Task T3_062_Director_cannot_approve_manager_step()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-062");
        using (Principal.Change(await GetPrincipalAsync("giamdoc")))
        {
            await VerifyPermissionAsync(Permission.Approve, true);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.ApproveAsync(submitted.Id, Decision(submitted)));
        }
        await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
    }

    [Fact]
    public async Task T3_063_Manager_cannot_reject_director_step()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-063");
        var advanced = await ApproveAsAsync(submitted, "truongphong");
        using (Principal.Change(await GetPrincipalAsync("truongphong")))
        {
            await VerifyPermissionAsync(Permission.Approve, true);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() =>
                Programs.RejectAsync(advanced.Id, Decision(advanced, "Rà soát lại")));
        }
        await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Approved, PromotionApprovalStatus.Pending);
    }

    [Fact]
    public async Task T3_064_Level_role_without_approve_permission_cannot_decide()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-064");
        await CreateActorAsync("t3-064", ManagerRole);
        await WithUnitOfWorkAsync(() =>
            GetRequiredService<IPermissionManager>().SetForRoleAsync(ManagerRole, Permission.Approve, false));

        using (Principal.Change(await GetPrincipalAsync("t3-064")))
        {
            await VerifyPermissionAsync(Permission.Default, true);
            await VerifyPermissionAsync(Permission.Approve, false);
            Assert.False((await Programs.GetApprovalAsync(submitted.Id)).CanDecide);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.ApproveAsync(submitted.Id, Decision(submitted)));
        }
        await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
    }

    [Fact]
    public async Task T3_066_Complete_permission_can_submit_without_approval_roles()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-066");
        await CreateActorAsync("t3-066", null, Permission.Complete);
        using var submitter = Principal.Change(await GetPrincipalAsync("t3-066"));
        await VerifyPermissionAsync(Permission.Complete, true);
        await VerifyPermissionAsync(Permission.Approve, false);
        await Programs.SubmitAsync(draft.Id, Version(draft));
        var saved = await AssertStepsAsync(draft.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Equal("t3-066", saved.Approval!.SubmittedByName);
    }

    [Fact]
    public async Task T3_067_View_permission_alone_cannot_submit()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-067");
        await CreateActorAsync("t3-067");
        using (Principal.Change(await GetPrincipalAsync("t3-067")))
        {
            await VerifyPermissionAsync(Permission.Default, true);
            await VerifyPermissionAsync(Permission.Complete, false);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.SubmitAsync(draft.Id, Version(draft)));
        }
        await AssertStepsAsync(draft.Id, PromotionStatus.Open);
    }

    [Fact]
    public async Task T3_068_Submitter_can_recall_without_admin_role_or_approve_permission()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-068");
        await CreateActorAsync("t3-068", null, Permission.Complete);
        using var submitter = Principal.Change(await GetPrincipalAsync("t3-068"));
        Assert.False(Principal.Principal.IsInRole("admin"));
        await VerifyPermissionAsync(Permission.Approve, false);
        var submitted = await Programs.SubmitAsync(draft.Id, Version(draft));
        await Programs.RecallAsync(draft.Id, Version(submitted));
        await AssertStepsAsync(draft.Id, PromotionStatus.Open,
            PromotionApprovalStatus.Recalled, PromotionApprovalStatus.Skipped);
    }

    [Fact]
    public async Task T3_070_Approver_cannot_recall_another_users_submission()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-070");
        using (Principal.Change(await GetPrincipalAsync("truongphong")))
        {
            await VerifyPermissionAsync(Permission.Approve, true);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Programs.RecallAsync(submitted.Id, Version(submitted)));
        }
        await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
    }

    [Fact]
    public async Task T3_072_Update_approval_setup_requires_permission()
    {
        using (Principal.Change(await GetPrincipalAsync("truongphong")))
        {
            await VerifyPermissionAsync(Permission.Default, true);
            await VerifyPermissionAsync(Permission.ApprovalSetup, false);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => Setup.UpdateLevelsAsync(new([])));
        }
        using var admin = Principal.Change(await GetPrincipalAsync());
        Assert.Equal(SeedLevels, await Setup.GetLevelsAsync());
    }

    [Fact]
    public async Task T3_079_Queue_omits_own_submission_when_self_approval_is_disabled()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await Setup.UpdateLevelsAsync(new([SeedLevels[0] with { AllowSelfApproval = false }, SeedLevels[1]]));
        var own = await DuplicateComboAsync("T3-079-A");
        var other = await SubmitComboAsync("T3-079-B");
        await CreateActorAsync("t3-079", ManagerRole, Permission.Complete);

        using var manager = Principal.Change(await GetPrincipalAsync("t3-079"));
        await VerifyPermissionAsync(Permission.Approve, true);
        await Programs.SubmitAsync(own.Id, Version(own));
        Assert.Equal(1, await Programs.GetAwaitingMyApprovalCountAsync());
        var queue = await Programs.GetListAsync(new() { AwaitingMyApproval = true });
        Assert.Equal(1, queue.TotalCount);
        Assert.Equal(other.Id, Assert.Single(queue.Items).Id);
    }

    [Fact]
    public async Task T3_080_Queue_is_empty_without_approve_permission()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await SubmitComboAsync("T3-080");
        await CreateActorAsync("t3-080", ManagerRole);
        await WithUnitOfWorkAsync(async () =>
        {
            var permissions = GetRequiredService<IPermissionManager>();
            foreach (var name in new[] { Permission.Approve, Permission.Comment, Permission.Export, Permission.Simulate, Permission.Budgets })
                await permissions.SetForRoleAsync(ManagerRole, name, false);
        });

        using var viewer = Principal.Change(await GetPrincipalAsync("t3-080"));
        await VerifyPermissionAsync(Permission.Default, true);
        await VerifyPermissionAsync(Permission.Approve, false);
        Assert.Equal(0, await Programs.GetAwaitingMyApprovalCountAsync());
        var queue = await Programs.GetListAsync(new() { AwaitingMyApproval = true });
        Assert.Equal(0, queue.TotalCount);
        Assert.Empty(queue.Items);
    }

    [Theory]
    [InlineData("T3-081", false)]
    [InlineData("T3-082", true)]
    public async Task T3_Export_requires_its_own_permission(string tc, bool single)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await Programs.CreateAsync(Draft(tc));
        await CreateActorAsync(tc.ToLowerInvariant());
        using var viewer = Principal.Change(await GetPrincipalAsync(tc.ToLowerInvariant()));
        await VerifyPermissionAsync(Permission.Default, true);
        await VerifyPermissionAsync(Permission.Export, false);

        await Assert.ThrowsAsync<AbpAuthorizationException>(() => single
            ? Excel.ExportOneAsync(draft.Id)
            : Excel.ExportAsync(new()));
    }

    [Fact]
    public async Task T3_083_Downloading_import_template_requires_import_permission()
    {
        using var manager = Principal.Change(await GetPrincipalAsync("truongphong"));
        await VerifyPermissionAsync(Permission.Export, true);
        await VerifyPermissionAsync(Permission.Import, false);
        await Assert.ThrowsAsync<AbpAuthorizationException>(() => Excel.GetTemplateAsync());
    }

    [Theory]
    [InlineData("T3-084", false)]
    [InlineData("T3-085", true)]
    public async Task T3_Check_and_import_require_import_permission(string tc, bool commit)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        using var book = await TemplateAsync(tc);
        var bytes = WorkbookBytes(book);
        using (var file = WorkbookFile(bytes))
            Assert.True((await Excel.CheckImportAsync(new(file))).IsValid);

        using (Principal.Change(await GetPrincipalAsync("truongphong")))
        using (var file = WorkbookFile(bytes))
        {
            await VerifyPermissionAsync(Permission.Export, true);
            await VerifyPermissionAsync(Permission.Import, false);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => commit
                ? Excel.ImportAsync(new(file))
                : Excel.CheckImportAsync(new(file)));
        }
        Assert.Empty((await Programs.GetListAsync(new() { Search = tc })).Items);
    }
}
