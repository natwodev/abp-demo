using System;
using Volo.Abp.Domain.Entities;

namespace AbpDemo.Promotions;

public class PromotionApprovalLevel(Guid id) : Entity<Guid>(id)
{
    public int Order { get; set; }
    public string Name { get; set; } = "";
    public string RoleName { get; set; } = "";
    public bool AllowSelfApproval { get; set; }
}

public class PromotionApprovalStep(Guid id) : Entity<Guid>(id)
{
    public Guid ProgramId { get; set; }
    public int SubmissionNo { get; set; }
    public int Order { get; set; }
    public string LevelName { get; set; } = "";
    public string RoleName { get; set; } = "";
    public bool AllowSelfApproval { get; set; }
    public PromotionApprovalStatus Status { get; set; }
    public Guid? SubmittedById { get; set; }
    public string? SubmittedByName { get; set; }
    public DateTime SubmittedAt { get; set; }
    public Guid? DecidedById { get; set; }
    public string? DecidedByName { get; set; }
    public DateTime? DecidedAt { get; set; }
    public string? Comment { get; set; }

    public void Decide(PromotionApprovalStatus status, Guid userId, string? name, DateTime at, string? comment = null)
    {
        Status = status;
        DecidedById = userId;
        DecidedByName = name;
        DecidedAt = at;
        Comment = comment;
    }
}
