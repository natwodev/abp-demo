using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Volo.Abp.Application.Services;

namespace AbpDemo.Promotions;

public interface IPromotionApprovalSetupAppService : IApplicationService
{
    Task<IReadOnlyList<PromotionApprovalLevelDto>> GetLevelsAsync();
    Task<IReadOnlyList<string>> GetRolesAsync();
    Task<IReadOnlyList<PromotionApprovalLevelDto>> UpdateLevelsAsync(SavePromotionApprovalSetupDto input);
}

public sealed record PromotionApprovalLevelDto(int Order, string Name, string RoleName, bool AllowSelfApproval);
public sealed record SavePromotionApprovalSetupDto(IReadOnlyList<PromotionApprovalLevelDto> Levels);
public sealed record PromotionDecisionDto(string ConcurrencyStamp, int SubmissionNo, int Order, string? Comment = null);
public sealed record PromotionApprovalStepDto(Guid Id, int SubmissionNo, int Order, string LevelName, string RoleName,
    bool AllowSelfApproval, PromotionApprovalStatus Status, Guid? SubmittedById, string? SubmittedByName, DateTime SubmittedAt,
    Guid? DecidedById, string? DecidedByName, DateTime? DecidedAt, string? Comment);
public sealed record PromotionPendingStepDto(int Order, int Total, string LevelName);
public sealed record PromotionApprovalDto(int ConfiguredLevelCount, int SubmissionNo, Guid? SubmittedById,
    string? SubmittedByName, DateTime? SubmittedAt, IReadOnlyList<PromotionApprovalStepDto> Steps,
    bool CanDecide, bool CanRecall);
public sealed record PromotionExplanationDto(string Text);
