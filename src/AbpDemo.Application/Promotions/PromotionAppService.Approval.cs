using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.Identity;
using Volo.Abp.Linq;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

public partial class PromotionAppService
{
    [Authorize(AbpDemoPermissions.Promotions.Complete)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionDto> SubmitAsync(Guid id, PromotionVersionDto input)
    {
        var program = await VersionedAsync(id, input.ConcurrencyStamp);
        var levels = (await Repository<PromotionApprovalLevel>().GetListAsync()).OrderBy(x => x.Order).ToList();
        var actor = await LiveUserAsync();
        var now = Clock.Now;
        program.Submit(actor?.Id, actor?.UserName, now, levels.Count > 0);
        if (levels.Count == 0)
            return await ChangeStatusAsync(program, PromotionAction.Completed);

        var steps = levels.Select(level => new PromotionApprovalStep(GuidGenerator.Create())
        {
            ProgramId = id, SubmissionNo = program.SubmissionNo, Order = level.Order, LevelName = level.Name,
            RoleName = level.RoleName, AllowSelfApproval = level.AllowSelfApproval, SubmittedAt = now,
            SubmittedById = actor?.Id, SubmittedByName = actor?.UserName,
            Status = level.Order == 1 ? PromotionApprovalStatus.Pending : PromotionApprovalStatus.Waiting
        }).ToList();
        if (actor is null)
            throw new AbpAuthorizationException();
        await Repository<PromotionApprovalStep>().InsertManyAsync(steps);
        return await ChangeStatusAsync(program, PromotionAction.Submitted, steps[0]);
    }

    [Authorize(AbpDemoPermissions.Promotions.Approve)]
    [UnitOfWork(true)]
    public virtual Task<PromotionDto> ApproveAsync(Guid id, PromotionDecisionDto input) => DecideAsync(id, input, true);

    [Authorize(AbpDemoPermissions.Promotions.Approve)]
    [UnitOfWork(true)]
    public virtual Task<PromotionDto> RejectAsync(Guid id, PromotionDecisionDto input) => DecideAsync(id, input, false);

    [UnitOfWork(true)]
    public virtual async Task<PromotionDto> RecallAsync(Guid id, PromotionVersionDto input)
    {
        var program = await VersionedAsync(id, input.ConcurrencyStamp);
        program.EnsurePending();
        var actor = await LiveUserAsync();
        if (actor is null || (actor.Id != program.SubmittedById && !(await RoleNamesAsync(actor)).Contains("admin")))
            throw new AbpAuthorizationException(code: PromotionErrorCodes.ApprovalRecallNotAllowed);

        var steps = await CurrentStepsAsync(program);
        var pending = PendingStep(steps);
        pending.Decide(PromotionApprovalStatus.Recalled, actor.Id, actor.UserName, Clock.Now);
        foreach (var step in steps.Where(x => x.Status == PromotionApprovalStatus.Waiting))
            step.Status = PromotionApprovalStatus.Skipped;
        await Repository<PromotionApprovalStep>().UpdateManyAsync(steps);
        program.Recall();
        return await ChangeStatusAsync(program, PromotionAction.Recalled, pending);
    }

    public virtual async Task<PromotionApprovalDto> GetApprovalAsync(Guid id) =>
        await ApprovalAsync(await Repository<PromotionProgram>().GetAsync(id));

    public virtual async Task<int> GetAwaitingMyApprovalCountAsync() =>
        await AsyncExecuter.CountAsync(await FilterProgramsAsync(new() { AwaitingMyApproval = true }));

    private async Task<PromotionDto> DecideAsync(Guid id, PromotionDecisionDto input, bool approved)
    {
        var program = await VersionedAsync(id, input.ConcurrencyStamp);
        program.EnsurePending();
        var steps = await CurrentStepsAsync(program);
        var pending = PendingStep(steps);
        if (input.SubmissionNo != program.SubmissionNo || input.Order != pending.Order)
            throw new BusinessException(PromotionErrorCodes.ApprovalStepChanged);
        var actor = await LiveUserAsync();
        // Có mã lỗi thì màn hiện đúng lý do thay vì «lỗi nội bộ»; vẫn là lỗi quyền (403).
        if (actor is null || !CanDecide(pending, actor.Id, await RoleNamesAsync(actor)))
            throw new AbpAuthorizationException(code: PromotionErrorCodes.ApprovalNotAllowed);
        var comment = input.Comment?.Trim();
        if ((!approved && string.IsNullOrEmpty(comment)) || comment?.Length > 500)
            throw new BusinessException(PromotionErrorCodes.ApprovalComment);
        pending.Decide(approved ? PromotionApprovalStatus.Approved : PromotionApprovalStatus.Rejected,
            actor.Id, actor.UserName, Clock.Now, comment);

        var waiting = steps.Where(x => x.Status == PromotionApprovalStatus.Waiting).ToList();
        if (approved && waiting.FirstOrDefault() is { } next)
            next.Status = PromotionApprovalStatus.Pending;
        else
        {
            program.FinishApproval(approved);
            foreach (var step in waiting)
                step.Status = PromotionApprovalStatus.Skipped;
        }

        await Repository<PromotionApprovalStep>().UpdateManyAsync(steps);
        return await ChangeStatusAsync(program, approved ? PromotionAction.Approved : PromotionAction.Rejected, pending);
    }

    private async Task<PromotionApprovalDto> ApprovalAsync(PromotionProgram program)
    {
        var configured = await Repository<PromotionApprovalLevel>().GetCountAsync();
        var steps = (await Repository<PromotionApprovalStep>().GetListAsync(x => x.ProgramId == program.Id))
            .OrderByDescending(x => x.SubmissionNo).ThenBy(x => x.Order).ToList();
        var pending = steps.Find(x => x.Status == PromotionApprovalStatus.Pending && x.SubmissionNo == program.SubmissionNo);
        var actor = pending is null ? null : await LiveUserAsync();
        var roles = await RoleNamesAsync(actor);
        return new((int)configured, program.SubmissionNo, program.SubmittedById, program.SubmittedByName, program.SubmittedAt,
            steps.Select(x => new PromotionApprovalStepDto(x.Id, x.SubmissionNo, x.Order, x.LevelName, x.RoleName,
                x.AllowSelfApproval, x.Status, x.SubmittedById, x.SubmittedByName, x.SubmittedAt, x.DecidedById,
                x.DecidedByName, x.DecidedAt, x.Comment)).ToList(),
            pending is not null && CanDecide(pending, actor?.Id, roles) &&
                await AuthorizationService.IsGrantedAsync(AbpDemoPermissions.Promotions.Approve),
            pending is not null && actor is not null && (actor.Id == program.SubmittedById || roles.Contains("admin")));
    }

    private async Task<IQueryable<PromotionProgram>> AwaitingMineAsync(IQueryable<PromotionProgram> query)
    {
        var actor = await LiveUserAsync();
        if (actor is null || !await AuthorizationService.IsGrantedAsync(AbpDemoPermissions.Promotions.Approve))
            return query.Where(x => false);
        var roles = (await RoleNamesAsync(actor)).Select(x => x.ToUpperInvariant()).ToArray();
        var steps = await Repository<PromotionApprovalStep>().GetQueryableAsync();
        var actorId = actor.Id;
        return query.Where(x => x.Status == PromotionStatus.PendingApproval && steps.Any(step =>
            step.ProgramId == x.Id && step.Status == PromotionApprovalStatus.Pending &&
            step.SubmissionNo == x.SubmissionNo && roles.Contains(step.RoleName.ToUpper()) &&
            (step.AllowSelfApproval || step.SubmittedById != actorId)));
    }

    private async Task<List<PromotionApprovalStep>> CurrentStepsAsync(PromotionProgram program) =>
        (await Repository<PromotionApprovalStep>().GetListAsync(x => x.ProgramId == program.Id && x.SubmissionNo == program.SubmissionNo))
        .OrderBy(x => x.Order).ToList();

    private static PromotionApprovalStep PendingStep(List<PromotionApprovalStep> steps) =>
        steps.SingleOrDefault(x => x.Status == PromotionApprovalStatus.Pending)
        ?? throw new BusinessException(PromotionErrorCodes.ApprovalStepChanged);

    private async Task<IdentityUser?> LiveUserAsync() =>
        CurrentUser.Id is { } id ? await Repository<IdentityUser>().FindAsync(id) : null;

    private async Task<HashSet<string>> RoleNamesAsync(IdentityUser? actor)
    {
        var names = actor is null ? [] : await LazyServiceProvider.LazyGetRequiredService<IdentityUserManager>().GetRolesAsync(actor);
        return names.ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    private static bool CanDecide(PromotionApprovalStep step, Guid? actorId, HashSet<string> roles) =>
        actorId.HasValue && roles.Contains(step.RoleName) && (step.AllowSelfApproval || step.SubmittedById != actorId);
}
