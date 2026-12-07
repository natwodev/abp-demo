using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Volo.Abp.Application.Dtos;
using Volo.Abp.Application.Services;

namespace AbpDemo.Promotions;

public interface IPromotionAppService : IApplicationService
{
    Task<PagedResultDto<PromotionListItemDto>> GetListAsync(PromotionListInput input);
    Task<PromotionDto> GetAsync(Guid id);
    Task<PromotionDto> GetNewAsync();
    Task<PromotionDto> CreateAsync(SavePromotionDto input);
    Task<PromotionDto> UpdateAsync(Guid id, SavePromotionDto input);
    Task<PromotionDto> GetDuplicateAsync(Guid id);
    Task<PromotionDto> CompleteAsync(Guid id, PromotionVersionDto input);
    Task<PromotionDto> SubmitAsync(Guid id, PromotionVersionDto input);
    Task<PromotionDto> ApproveAsync(Guid id, PromotionDecisionDto input);
    Task<PromotionDto> RejectAsync(Guid id, PromotionDecisionDto input);
    Task<PromotionDto> RecallAsync(Guid id, PromotionVersionDto input);
    Task<int> GetAwaitingMyApprovalCountAsync();
    Task<PromotionApprovalDto> GetApprovalAsync(Guid id);
    Task<PromotionExplanationDto> ExplainAsync(SavePromotionDto input);
    Task<PromotionDto> CancelAsync(Guid id, PromotionVersionDto input);
    Task DeleteAsync(Guid id, string concurrencyStamp);
    Task<PromotionRuleValidationDto> ValidateRuleAsync(ValidatePromotionRuleDto input);
    Task<IReadOnlyList<PromotionPresetDto>> GetPresetsAsync(PromotionType? type = null);
    Task<PromotionPresetDto> CreatePresetAsync(SavePromotionPresetDto input);
    Task DeletePresetAsync(Guid id);
    Task<IReadOnlyList<PromotionCommentDto>> GetCommentsAsync(Guid id);
    Task<PromotionCommentDto> AddCommentAsync(Guid id, AddPromotionCommentDto input);
    Task<IReadOnlyList<PromotionHistoryDto>> GetHistoryAsync(Guid id);
}
