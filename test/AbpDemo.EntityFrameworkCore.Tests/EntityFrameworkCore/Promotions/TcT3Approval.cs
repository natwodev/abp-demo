using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Data;
using AbpDemo.Promotions;
using Microsoft.AspNetCore.Identity;
using Volo.Abp;
using Volo.Abp.Data;
using Volo.Abp.Identity;
using Volo.Abp.Security.Claims;
using Xunit;
using IdentityRole = Volo.Abp.Identity.IdentityRole;
using IdentityUser = Volo.Abp.Identity.IdentityUser;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    [Fact]
    public async Task T3_007_Persists_a_level_name_of_128_characters()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var level = new PromotionApprovalLevelDto(1, new string('A', 128), ManagerRole, true);
        await Setup.UpdateLevelsAsync(new([level]));
        Assert.Equal(level, Assert.Single(await Setup.GetLevelsAsync()));
    }

    [Theory]
    [InlineData("T3-008", 1, null, 129, ManagerRole)]
    [InlineData("T3-009", 1, 3, 10, ManagerRole)]
    [InlineData("T3-010", 1, 1, 10, ManagerRole)]
    [InlineData("T3-011", 0, null, 10, ManagerRole)]
    [InlineData("T3-012", -1, null, 10, ManagerRole)]
    [InlineData("T3-013", 1, null, 10, "T3-KHONG-TON-TAI")]
    public async Task T3_Invalid_setup_is_rejected_without_changing_saved_levels(
        string tc, int firstOrder, int? secondOrder, int nameLength, string role)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var levels = new[] { new PromotionApprovalLevelDto(firstOrder, new string('A', nameLength), role, true) }.ToList();
        if (secondOrder is { } order)
            levels.Add(new(order, "Kiểm soát", DirectorRole, false));

        var error = await Assert.ThrowsAsync<BusinessException>(() => Setup.UpdateLevelsAsync(new(levels)));
        Assert.True(error.Code == PromotionErrorCodes.ApprovalSetup, $"{tc}: {error.Code}");
        Assert.Equal(SeedLevels, await Setup.GetLevelsAsync());
    }

    [Fact]
    public async Task T3_014_First_seed_preserves_legacy_program_and_creates_approval_setup()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var existing = await FindProgramAsync("TET27-COMBO");
        await Setup.UpdateLevelsAsync(new([]));
        await WithUnitOfWorkAsync(async () =>
        {
            var roles = GetRequiredService<IdentityRoleManager>();
            foreach (var (roleName, userName) in new[] { (ManagerRole, "truongphong"), (DirectorRole, "giamdoc") })
            {
                var role = await roles.FindByNameAsync(roleName);
                Assert.NotNull(role);
                var user = await Users.FindByNameAsync(userName);
                Assert.NotNull(user);
                (await Users.DeleteAsync(user)).CheckErrors();
                (await roles.DeleteAsync(role)).CheckErrors();
                Assert.Null(await roles.FindByNameAsync(roleName));
            }
        });

        await SeedApprovalAsync();
        using var seededAdmin = Principal.Change(await GetPrincipalAsync());
        Assert.Equal(SeedLevels, await Setup.GetLevelsAsync());
        await WithUnitOfWorkAsync(async () =>
        {
            Assert.Equal(ManagerRole, Assert.Single(await Users.GetRolesAsync((await Users.FindByNameAsync("truongphong"))!)));
            Assert.Equal(DirectorRole, Assert.Single(await Users.GetRolesAsync((await Users.FindByNameAsync("giamdoc"))!)));
            var adminRoles = await Users.GetRolesAsync((await Users.FindByNameAsync("admin"))!);
            Assert.Contains(ManagerRole, adminRoles);
            Assert.Contains(DirectorRole, adminRoles);
        });
        var saved = await FindProgramAsync(existing.Code);
        Assert.Equal((existing.Id, existing.Code, existing.Status), (saved.Id, saved.Code, saved.Status));
    }

    [Fact]
    public async Task T3_015_Reseeding_twice_keeps_single_roles_users_and_levels()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await SeedApprovalAsync();
        await SeedApprovalAsync();

        Assert.Equal(SeedLevels, await Setup.GetLevelsAsync());
        await WithUnitOfWorkAsync(async () =>
        {
            foreach (var (roleName, userName) in new[] { (ManagerRole, "truongphong"), (DirectorRole, "giamdoc") })
            {
                Assert.Single(await Repository<IdentityRole>().GetListAsync(x => x.Name == roleName));
                Assert.Single(await Repository<IdentityUser>().GetListAsync(x => x.UserName == userName));
            }
        });
    }

    [Fact]
    public async Task T3_016_Reseeding_does_not_recreate_removed_levels()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await Setup.UpdateLevelsAsync(new([]));
        await SeedApprovalAsync();
        Assert.Empty(await Setup.GetLevelsAsync());
    }

    [Fact]
    public async Task T3_017_Reseeding_does_not_restore_a_removed_admin_role()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        await WithUnitOfWorkAsync(async () =>
        {
            var user = await Users.FindByNameAsync("admin");
            Assert.NotNull(user);
            (await Users.RemoveFromRoleAsync(user, DirectorRole)).CheckErrors();
        });
        await SeedApprovalAsync();
        Assert.DoesNotContain(DirectorRole, (await GetPrincipalAsync("admin")).FindAll(AbpClaimTypes.Role).Select(x => x.Value));
    }

    [Fact]
    public async Task T3_019_Submission_records_program_actor_clock_and_steps()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-019");
        var persisted = await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        var user = Guid.Parse(Principal.Principal.FindFirst(AbpClaimTypes.UserId)!.Value);
        var expected = new DateTime(2026, 12, 7, 9, 0, 0);
        var approval = persisted.Approval!;
        Assert.Equal((1, (Guid?)user, "admin", (DateTime?)expected),
            (approval.SubmissionNo, approval.SubmittedById, approval.SubmittedByName, approval.SubmittedAt));
        await WithUnitOfWorkAsync(async () =>
        {
            var ids = approval.Steps.Select(step => step.Id).ToArray();
            var steps = await Repository<PromotionApprovalStep>().GetListAsync(step => ids.Contains(step.Id));
            Assert.Equal(2, steps.Count);
            Assert.All(steps, step => Assert.Equal((submitted.Id, 1, (Guid?)user, "admin", expected),
                (step.ProgramId, step.SubmissionNo, step.SubmittedById, step.SubmittedByName, step.SubmittedAt)));
        });
    }

    [Fact]
    public async Task T3_023_Rejecting_last_level_preserves_first_decision()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-023");
        var advanced = await ApproveAsAsync(submitted, "truongphong");
        const string reason = "Cần rà soát mức tặng.";
        await RejectAsAsync(advanced, "giamdoc", reason);
        var saved = await AssertStepsAsync(submitted.Id, PromotionStatus.Rejected,
            PromotionApprovalStatus.Approved, PromotionApprovalStatus.Rejected);
        Assert.Equal(advanced.Approval!.Steps[0], saved.Approval!.Steps[0]);
        Assert.Equal(("giamdoc", reason), (saved.Approval.Steps[1].DecidedByName, saved.Approval.Steps[1].Comment));
    }

    [Theory]
    [InlineData("T3-024", "", 0)]
    [InlineData("T3-025", "   ", 0)]
    [InlineData("T3-027", null, 501)]
    public async Task T3_Invalid_rejection_reason_keeps_pending_step(string tc, string? comment, int length)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync(tc);
        using (Principal.Change(await GetPrincipalAsync("truongphong")))
        {
            var error = await Assert.ThrowsAsync<BusinessException>(() =>
                Programs.RejectAsync(submitted.Id, Decision(submitted, comment ?? new string('A', length))));
            Assert.Equal(PromotionErrorCodes.ApprovalComment, error.Code);
        }

        var saved = await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Null(saved.Approval!.Steps[0].Comment);
    }

    [Fact]
    public async Task T3_026_Reject_persists_all_500_characters()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-026");
        var comment = new string('A', 500);
        await RejectAsAsync(submitted, "truongphong", comment);
        var saved = await AssertStepsAsync(submitted.Id, PromotionStatus.Rejected,
            PromotionApprovalStatus.Rejected, PromotionApprovalStatus.Skipped);
        Assert.Equal(comment, saved.Approval!.Steps[0].Comment);
    }

    [Fact]
    public async Task T3_030_Recall_first_step_skips_second_and_reopens()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-030");
        await Programs.RecallAsync(submitted.Id, Version(submitted));
        await AssertStepsAsync(submitted.Id, PromotionStatus.Open,
            PromotionApprovalStatus.Recalled, PromotionApprovalStatus.Skipped);
    }

    [Fact]
    public async Task T3_032_Cancel_requires_completed_status()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-032");
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.CancelAsync(submitted.Id, Version(submitted)));
        Assert.Equal(PromotionErrorCodes.PromotionCompletedRequired, error.Code);
        await AssertStepsAsync(submitted.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
    }

    [Fact]
    public async Task T3_033_Approving_open_program_cannot_create_a_decision()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-033");
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            Programs.ApproveAsync(draft.Id, new(draft.ConcurrencyStamp!, 0, 1)));
        Assert.Equal(PromotionErrorCodes.ApprovalPendingRequired, error.Code);
        await AssertStepsAsync(draft.Id, PromotionStatus.Open);
        Assert.DoesNotContain(await Programs.GetHistoryAsync(draft.Id), x => x.Action == PromotionAction.Approved);
    }

    [Fact]
    public async Task T3_034_Recall_cannot_change_a_completed_program()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var completed = await MoveToAsync(await DuplicateComboAsync("T3-034"), PromotionStatus.Completed);
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.RecallAsync(completed.Id, Version(completed)));
        Assert.Equal(PromotionErrorCodes.ApprovalPendingRequired, error.Code);
        await AssertStepsAsync(completed.Id, PromotionStatus.Completed,
            PromotionApprovalStatus.Approved, PromotionApprovalStatus.Approved);
    }

    [Fact]
    public async Task T3_035_Legacy_complete_submits_when_levels_exist()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await DuplicateComboAsync("T3-035");
        await Programs.CompleteAsync(draft.Id, Version(draft));
        await AssertStepsAsync(draft.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
    }

    [Fact]
    public async Task T3_036_Approval_snapshots_keep_original_level_name()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var previous = await SubmitComboAsync("T3-036-OLD");
        await Setup.UpdateLevelsAsync(new([SeedLevels[0] with { Name = "Điều phối duyệt" }, SeedLevels[1]]));
        var next = await SubmitComboAsync("T3-036-NEW");

        Assert.Equal("Trưởng phòng", (await Programs.GetApprovalAsync(previous.Id)).Steps[0].LevelName);
        Assert.Equal("Điều phối duyệt", (await Programs.GetApprovalAsync(next.Id)).Steps[0].LevelName);
    }

    [Fact]
    public async Task T3_037_Approval_snapshots_keep_original_level_role()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var previous = await SubmitComboAsync("T3-037-OLD");
        await Setup.UpdateLevelsAsync(new([SeedLevels[0] with { RoleName = DirectorRole }, SeedLevels[1]]));
        var next = await SubmitComboAsync("T3-037-NEW");

        using var manager = Principal.Change(await GetPrincipalAsync("truongphong"));
        var original = await Programs.GetApprovalAsync(previous.Id);
        var updated = await Programs.GetApprovalAsync(next.Id);
        Assert.Equal(ManagerRole, original.Steps[0].RoleName);
        Assert.True(original.CanDecide);
        Assert.Equal(DirectorRole, updated.Steps[0].RoleName);
        Assert.False(updated.CanDecide);
    }

    [Fact]
    public async Task T3_038_Approval_snapshots_keep_original_self_approval_setting()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var previous = await SubmitComboAsync("T3-038-OLD");
        await Setup.UpdateLevelsAsync(new([SeedLevels[0] with { AllowSelfApproval = false }, SeedLevels[1]]));
        var next = await SubmitComboAsync("T3-038-NEW");

        Assert.True((await Programs.GetApprovalAsync(previous.Id)).Steps[0].AllowSelfApproval);
        Assert.False((await Programs.GetApprovalAsync(next.Id)).Steps[0].AllowSelfApproval);
    }

    [Fact]
    public async Task T3_039_Removing_all_levels_only_affects_new_submissions()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var previous = await SubmitComboAsync("T3-039-OLD");
        await Setup.UpdateLevelsAsync(new([]));
        var next = await SubmitComboAsync("T3-039-NEW");

        await AssertStepsAsync(previous.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Equal(1, (await AssertStepsAsync(next.Id, PromotionStatus.Completed)).DocStatus);
    }

    [Fact]
    public async Task T3_044_Old_submission_decision_cannot_affect_current_step()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var first = await SubmitComboAsync("T3-044");
        var rejected = await RejectAsAsync(first, "truongphong", "Thiếu điều kiện");
        var next = await Programs.SubmitAsync(first.Id, Version(rejected));
        await AssertWrongDecisionAsync(next, new(next.ConcurrencyStamp!, 1, 1));
    }

    [Fact]
    public async Task T3_045_Decision_targeting_wrong_order_is_rejected()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var submitted = await SubmitComboAsync("T3-045");
        await AssertWrongDecisionAsync(submitted, Decision(submitted) with { Order = 2 });
    }

    [Theory]
    [InlineData("T3-047", PromotionStatus.PendingApproval, false)]
    [InlineData("T3-048", PromotionStatus.PendingApproval, true)]
    [InlineData("T3-049", PromotionStatus.Completed, false)]
    [InlineData("T3-050", PromotionStatus.Completed, true)]
    [InlineData("T3-051", PromotionStatus.Cancelled, false)]
    public async Task T3_Locked_program_rejects_update_or_delete(string tc, PromotionStatus status, bool delete)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await MoveToAsync(await DuplicateComboAsync(tc), status);
        var originalName = program.Description;
        program.Description = "T3 Tên mới";
        var error = await Assert.ThrowsAsync<BusinessException>(() => delete
            ? Programs.DeleteAsync(program.Id, program.ConcurrencyStamp!)
            : Programs.UpdateAsync(program.Id, program));
        Assert.Equal(PromotionErrorCodes.PromotionOpenRequired, error.Code);
        var saved = await Programs.GetAsync(program.Id);
        Assert.Equal((status, originalName), (saved.Status, saved.Description));
    }

    // V14: chương trình đã hủy xoá được (chỉ ẩn); trước đây T3-052 chờ lỗi PromotionOpenRequired.
    [Fact]
    public async Task T3_052_Cancelled_program_can_be_deleted()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await MoveToAsync(await DuplicateComboAsync("T3-052"), PromotionStatus.Cancelled);
        await Programs.DeleteAsync(program.Id, program.ConcurrencyStamp!);
        await Assert.ThrowsAsync<Volo.Abp.Domain.Entities.EntityNotFoundException<PromotionProgram>>(() => Programs.GetAsync(program.Id));
    }

    private Task SeedApprovalAsync() => GetRequiredService<PromotionApprovalSeedContributor>().SeedAsync(new DataSeedContext());

    private async Task AssertWrongDecisionAsync(PromotionDto program, PromotionDecisionDto decision)
    {
        var error = await Assert.ThrowsAsync<BusinessException>(() => Programs.ApproveAsync(program.Id, decision));
        Assert.Equal(PromotionErrorCodes.ApprovalStepChanged, error.Code);
        var saved = await AssertStepsAsync(program.Id, PromotionStatus.PendingApproval,
            PromotionApprovalStatus.Pending, PromotionApprovalStatus.Waiting);
        Assert.Equal(program.Approval!.SubmissionNo, saved.Approval!.SubmissionNo);
    }
}
