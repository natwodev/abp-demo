using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Logging;
using Volo.Abp;
using Volo.Abp.Application.Dtos;
using Volo.Abp.BlobStoring;
using Volo.Abp.Data;
using Volo.Abp.DependencyInjection;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

[ExposeServices(typeof(PromotionAppService), typeof(IPromotionAppService), typeof(IPromotionExcelAppService))]
[Authorize(AbpDemoPermissions.Promotions.Default)]
public partial class PromotionAppService(PromotionManager manager, PromotionRuleValidator validator) : AbpDemoAppService, IPromotionAppService, IPromotionExcelAppService
{
    private IRepository<T, Guid> Repository<T>() where T : class, IEntity<Guid> =>
        LazyServiceProvider.LazyGetRequiredService<IRepository<T, Guid>>();

    public virtual async Task<PagedResultDto<PromotionListItemDto>> GetListAsync(PromotionListInput input)
    {
        var query = await FilterProgramsAsync(input);
        var count = await AsyncExecuter.LongCountAsync(query);
        var page = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code)
            .Skip(input.SkipCount).Take(input.MaxResultCount));
        var pendingIds = page.Where(x => x.Status == PromotionStatus.PendingApproval).Select(x => x.Id).ToArray();
        var steps = (await Repository<PromotionApprovalStep>().GetListAsync(x => pendingIds.Contains(x.ProgramId)))
            .ToLookup(x => (x.ProgramId, x.SubmissionNo));
        return new(count, page.Select(x =>
        {
            var group = steps[(x.Id, x.SubmissionNo)];
            var pending = group.FirstOrDefault(y => y.Status == PromotionApprovalStatus.Pending);
            return new PromotionListItemDto(x.Id, x.Code, x.Description, x.PromotionType, x.PromoBy, x.BreakBy,
                x.FromDate, x.ToDate, x.Status, x.DocStatus, x.ConcurrencyStamp,
                pending is null ? null : new(pending.Order, group.Count(), pending.LevelName));
        }).ToList());
    }

    private async Task<IQueryable<PromotionProgram>> FilterProgramsAsync(PromotionListInput input)
    {
        var query = await Repository<PromotionProgram>().GetQueryableAsync();
        if (input.PromotionType.HasValue)
            query = query.Where(x => x.PromotionType == input.PromotionType);
        if (input.Status.HasValue)
            query = query.Where(x => x.Status == input.Status);
        if (!string.IsNullOrWhiteSpace(input.Search))
        {
            var term = input.Search.Trim().ToUpperInvariant();
            query = query.Where(x => x.Code.Contains(term) || x.Description.ToUpper().Contains(term));
        }
        return input.AwaitingMyApproval ? await AwaitingMineAsync(query) : query;
    }

    public virtual async Task<PromotionDto> GetAsync(Guid id) => await MapAsync(await Repository<PromotionProgram>().GetAsync(id));

    public virtual Task<PromotionDto> GetNewAsync()
    {
        var today = DateOnly.FromDateTime(Clock.Now);
        return Task.FromResult(new PromotionDto { ApplyFor = "C", FromDate = today, ToDate = today.AddDays(30) });
    }

    [Authorize(AbpDemoPermissions.Promotions.Create)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionDto> CreateAsync(SavePromotionDto input)
    {
        var program = new PromotionProgram(GuidGenerator.Create());
        var sourceId = input.DuplicateSourceId;
        if (sourceId.HasValue)
        {
            await AuthorizationService.CheckAsync(AbpDemoPermissions.Promotions.Duplicate);
            await Repository<PromotionProgram>().GetAsync(sourceId.Value);
        }
        await ReportingTakenCodeAsync([program], async () =>
        {
            await SaveAsync(program, input, true);
            await RecordAsync(program.Id, sourceId.HasValue ? PromotionAction.Duplicated : PromotionAction.Created, sourceId?.ToString());
            await CurrentUnitOfWork!.SaveChangesAsync();
        });
        return await MapAsync(program);
    }

    [Authorize(AbpDemoPermissions.Promotions.Update)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionDto> UpdateAsync(Guid id, SavePromotionDto input)
    {
        var program = await VersionedAsync(id, input.ConcurrencyStamp);
        await ReportingTakenCodeAsync([program], async () =>
        {
            await SaveAsync(program, input, false);
            await RecordAsync(id, PromotionAction.Updated);
            await CurrentUnitOfWork!.SaveChangesAsync();
        });
        return await MapAsync(program);
    }

    // Hai người cùng lưu một mã thì cả hai đều qua bước kiểm tra trùng; chỉ mục duy nhất chặn người sau bằng
    // lỗi cơ sở dữ liệu thô. Đổi lỗi đó thành «mã đã tồn tại».
    private async Task ReportingTakenCodeAsync(IReadOnlyList<PromotionProgram> programs, Func<Task> save)
    {
        try
        {
            await save();
        }
        catch (Exception exception) when (exception is not (BusinessException or OperationCanceledException))
        {
            if (await FindTakenCodeAsync(programs) is { } code)
                throw new BusinessException(PromotionErrorCodes.PromotionCodeExists).WithData("Code", code);
            throw;
        }
    }

    // Giao dịch đang chạy đã hỏng nên phải tra bằng kết nối khác. Tra không được thì để nguyên lỗi ban đầu.
    private async Task<string?> FindTakenCodeAsync(IReadOnlyList<PromotionProgram> programs)
    {
        try
        {
            using var check = LazyServiceProvider.LazyGetRequiredService<IUnitOfWorkManager>()
                .Begin(requiresNew: true, isTransactional: false);
            using var includeDeleted = LazyServiceProvider.LazyGetRequiredService<IDataFilter>().Disable<ISoftDelete>();
            foreach (var program in programs)
            {
                var (id, code) = (program.Id, program.Code);
                if (await Repository<PromotionProgram>().AnyAsync(x => x.Code == code && x.Id != id))
                    return code;
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Logger.LogWarning(exception, "Could not check whether the promotion code is taken");
        }
        return null;
    }

    [Authorize(AbpDemoPermissions.Promotions.Duplicate)]
    public virtual async Task<PromotionDto> GetDuplicateAsync(Guid id)
    {
        var draft = await GetAsync(id);
        draft.Id = Guid.Empty;
        draft.Code = "";
        draft.ConcurrencyStamp = null;
        draft.Status = PromotionStatus.Open;
        draft.DocStatus = 0;
        draft.CreationTime = default;
        draft.DuplicateSourceId = id;
        draft.Approval = null;
        foreach (var tier in draft.Breaks)
        {
            tier.Id = Guid.Empty;
            foreach (var gift in tier.FreeItems)
                gift.Id = Guid.Empty;
        }
        return draft;
    }

    [Authorize(AbpDemoPermissions.Promotions.Complete)]
    [UnitOfWork(true)]
    public virtual Task<PromotionDto> CompleteAsync(Guid id, PromotionVersionDto input) => SubmitAsync(id, input);

    [Authorize(AbpDemoPermissions.Promotions.Cancel)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionDto> CancelAsync(Guid id, PromotionVersionDto input)
    {
        var program = await VersionedAsync(id, input.ConcurrencyStamp);
        program.Cancel();
        return await ChangeStatusAsync(program, PromotionAction.Cancelled);
    }

    [Authorize(AbpDemoPermissions.Promotions.Delete)]
    [UnitOfWork(true)]
    public virtual async Task DeleteAsync(Guid id, string concurrencyStamp)
    {
        var program = await VersionedAsync(id, concurrencyStamp);
        program.EnsureEditable();
        if (!await LazyServiceProvider.LazyGetRequiredService<IPromotionWriteLock>().TryLockEditableAsync(id, concurrencyStamp))
            throw new AbpDbConcurrencyException(L[PromotionErrorCodes.PromotionConcurrency]);
        var images = Repository<PromotionImage>();
        var blobs = LazyServiceProvider.LazyGetRequiredService<IBlobContainer<PromotionImageContainer>>();
        var attachments = await images.GetListAsync(x => x.ProgramId == id);
        foreach (var image in attachments)
            await blobs.DeleteAsync(image.BlobName);
        await images.DeleteManyAsync(attachments);
        await manager.DeleteAsync(program);
    }

    public virtual Task<PromotionRuleValidationDto> ValidateRuleAsync(ValidatePromotionRuleDto input)
    {
        var (tree, issues) = validator.Validate(input.PromotionType, input.RuleTreeJson);
        return Task.FromResult(new PromotionRuleValidationDto(issues.Count == 0,
            issues.Select(x => new PromotionRuleIssueDto(x.Path, x.Code,
                L[PromotionErrorCodes.Prefix + (x.Detail ?? x.Code)])).ToList())
        {
            Warnings = issues.Count == 0 && !PromotionRules.HasConditions(tree!.Root)
                ? [L["PromoUI:NoConditionWarning"]] : []
        });
    }

    public virtual async Task<IReadOnlyList<PromotionPresetDto>> GetPresetsAsync(PromotionType? type = null)
    {
        var userId = CurrentUser.Id;
        return (await Repository<PromotionPredicatePreset>().GetListAsync(x =>
            (x.IsShared || x.CreatorId == userId) && (!type.HasValue || x.PromotionType == type)))
            .OrderBy(x => x.Name).Select(ToPreset).ToList();
    }

    [Authorize(AbpDemoPermissions.Promotions.Presets)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionPresetDto> CreatePresetAsync(SavePromotionPresetDto input)
    {
        var name = input.Name?.Trim() ?? "";
        if (name.Length is 0 or > 128 || input.Description?.Length > 500 || !Enum.IsDefined(input.PromotionType))
            throw new BusinessException(PromotionErrorCodes.PromotionPresetInvalid);
        manager.ValidateRules(input.PromotionType, input.RuleTreeJson);
        var item = new PromotionPredicatePreset(GuidGenerator.Create())
        {
            Name = name, Description = input.Description?.Trim(), PromotionType = input.PromotionType,
            RuleTreeJson = input.RuleTreeJson, IsShared = input.IsShared
        };
        await Repository<PromotionPredicatePreset>().InsertAsync(item, autoSave: true);
        return ToPreset(item);
    }

    [Authorize(AbpDemoPermissions.Promotions.Presets)]
    [UnitOfWork(true)]
    public virtual async Task DeletePresetAsync(Guid id)
    {
        var item = await Repository<PromotionPredicatePreset>().GetAsync(id);
        if (!item.IsShared && item.CreatorId != CurrentUser.Id)
            throw new EntityNotFoundException(typeof(PromotionPredicatePreset), id);
        await Repository<PromotionPredicatePreset>().DeleteAsync(item);
    }

    public virtual async Task<IReadOnlyList<PromotionCommentDto>> GetCommentsAsync(Guid id)
    {
        await Repository<PromotionProgram>().GetAsync(id);
        var rows = await Repository<PromotionComment>().GetListAsync(x => x.PromotionProgramId == id);
        var users = await NamesAsync(rows.Select(x => x.CreatorId));
        return rows.OrderByDescending(x => x.CreationTime).Select(x => new PromotionCommentDto(x.Id, x.Text,
            x.CreationTime, x.CreatorId, Name(x.CreatorId, users))).ToList();
    }

    [Authorize(AbpDemoPermissions.Promotions.Comment)]
    [UnitOfWork(true)]
    public virtual async Task<PromotionCommentDto> AddCommentAsync(Guid id, AddPromotionCommentDto input)
    {
        await Repository<PromotionProgram>().GetAsync(id);
        var comment = input.Text?.Trim() ?? "";
        if (comment.Length is 0 or > 2000)
            throw new BusinessException(PromotionErrorCodes.PromotionCommentInvalid);
        var row = new PromotionComment(GuidGenerator.Create()) { PromotionProgramId = id, Text = comment };
        await Repository<PromotionComment>().InsertAsync(row, autoSave: true);
        return new(row.Id, row.Text, row.CreationTime, row.CreatorId, CurrentUser.UserName);
    }

    public virtual async Task<IReadOnlyList<PromotionHistoryDto>> GetHistoryAsync(Guid id)
    {
        await Repository<PromotionProgram>().GetAsync(id);
        var rows = await Repository<PromotionHistory>().GetListAsync(x => x.PromotionProgramId == id);
        var users = await NamesAsync(rows.Select(x => x.CreatorId));
        return rows.OrderByDescending(x => x.CreationTime).Select(x => new PromotionHistoryDto(x.Id, x.Action,
            x.Note, x.CreationTime, x.CreatorId, Name(x.CreatorId, users), x.ApprovalOrder, x.ApprovalLevelName, x.SubmissionNo)).ToList();
    }

    private async Task SaveAsync(PromotionProgram program, SavePromotionDto input, bool isNew)
    {
        PromotionMapping.Apply(input, program);
        var (breaks, gifts) = BuildDetails(program.Id, input);
        await manager.SaveAsync(program, input.RuleTreeJson, breaks, gifts,
            (input.ExcludedPromotionIds ?? []).ToHashSet(), isNew);
    }

    private (List<PromotionBreak> Breaks, List<PromotionFreeItem> Gifts) BuildDetails(Guid programId, SavePromotionDto input)
    {
        var breaks = new List<PromotionBreak>();
        var gifts = new List<PromotionFreeItem>();
        foreach (var row in input.Breaks ?? [])
        {
            if (row is null)
                throw new BusinessException(PromotionErrorCodes.PromotionBreakInvalid).WithData("Idx", breaks.Count + 1)
                    .WithData("Detail", L[PromotionErrorCodes.Prefix + "TierMissing"].Value);
            var tier = new PromotionBreak(GuidGenerator.Create())
            {
                PromotionProgramId = programId, Idx = breaks.Count + 1, Description = row.Description?.Trim() ?? "",
                BreakValue = row.BreakValue, Discount = row.Discount, UpperLimit = row.UpperLimit,
                MaxCount = row.MaxCount, PromotionBudgetId = row.PromotionBudgetId,
                SuggestedThresholdType = row.SuggestedThresholdType, SuggestedThresholdValue = row.SuggestedThresholdValue
            };
            breaks.Add(tier);
            var idx = 0;
            foreach (var gift in row.FreeItems ?? [])
            {
                if (gift is null)
                    throw new BusinessException(PromotionErrorCodes.PromotionGiftInvalid).WithData("Idx", idx + 1);
                gifts.Add(new(GuidGenerator.Create())
                {
                    PromotionProgramId = programId, PromotionBreakId = tier.Id, Idx = ++idx,
                    ProductId = gift.ProductId, UomId = gift.UomId, Quantity = gift.Quantity,
                    WarehouseId = gift.WarehouseId, WarehouseLocationId = gift.WarehouseLocationId
                });
            }
        }
        return (breaks, gifts);
    }

    private async Task<PromotionDto> MapAsync(PromotionProgram program)
    {
        var id = program.Id;
        var dto = PromotionMapping.ToDto(program,
            await Repository<PromotionBreak>().GetListAsync(x => x.PromotionProgramId == id),
            await Repository<PromotionFreeItem>().GetListAsync(x => x.PromotionProgramId == id),
            (await Repository<PromotionExclusion>().GetListAsync(x => x.PromotionProgramId == id))
                .Select(x => x.ExcludedPromotionProgramId));
        dto.Approval = await ApprovalAsync(program);
        return dto;
    }

    private async Task<PromotionProgram> VersionedAsync(Guid id, string? stamp)
    {
        var program = await Repository<PromotionProgram>().GetAsync(id);
        if (string.IsNullOrWhiteSpace(stamp) || program.ConcurrencyStamp != stamp)
            throw new AbpDbConcurrencyException(L["AbpDemo:PromotionConcurrency"]);
        return program;
    }

    private async Task<PromotionDto> ChangeStatusAsync(PromotionProgram program, PromotionAction action,
        PromotionApprovalStep? step = null)
    {
        // Advancing a step must advance the aggregate stamp even while its status is unchanged.
        program.LastModificationTime = program.LastModificationTime is { } previous && previous >= Clock.Now
            ? previous.AddTicks(1) : Clock.Now;
        await Repository<PromotionProgram>().UpdateAsync(program);
        await RecordAsync(program.Id, action, step?.Comment, step);
        await CurrentUnitOfWork!.SaveChangesAsync();
        return await MapAsync(program);
    }

    private Task<PromotionHistory> RecordAsync(Guid id, PromotionAction action, string? note = null,
        PromotionApprovalStep? step = null) => Repository<PromotionHistory>().InsertAsync(new(GuidGenerator.Create())
        {
            PromotionProgramId = id, Action = action, Note = note, ApprovalOrder = step?.Order,
            ApprovalLevelName = step?.LevelName, SubmissionNo = step?.SubmissionNo
        });

    private static PromotionPresetDto ToPreset(PromotionPredicatePreset x) =>
        new(x.Id, x.Name, x.Description, x.PromotionType, x.RuleTreeJson, x.IsShared, x.CreationTime);

    private async Task<Dictionary<Guid, string>> NamesAsync(IEnumerable<Guid?> ids)
    {
        var keys = ids.OfType<Guid>().Distinct().ToArray();
        var users = await Repository<IdentityUser>().GetListAsync(x => keys.Contains(x.Id));
        return users.ToDictionary(x => x.Id, x => x.UserName);
    }

    private static string? Name(Guid? id, Dictionary<Guid, string> users) =>
        id.HasValue ? users.GetValueOrDefault(id.Value) : null;
}
