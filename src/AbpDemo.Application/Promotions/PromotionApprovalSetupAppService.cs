using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Identity;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

[Authorize(AbpDemoPermissions.Promotions.Default)]
[Authorize(AbpDemoPermissions.Promotions.ApprovalSetup)]
public class PromotionApprovalSetupAppService(IRepository<PromotionApprovalLevel, Guid> levels,
    IRepository<IdentityRole, Guid> roles, IUnitOfWorkManager unitOfWork) : AbpDemoAppService, IPromotionApprovalSetupAppService
{
    public virtual async Task<IReadOnlyList<PromotionApprovalLevelDto>> GetLevelsAsync() =>
        Map(await levels.GetListAsync());

    public virtual async Task<IReadOnlyList<string>> GetRolesAsync() =>
        (await roles.GetListAsync()).Select(x => x.Name).OrderBy(x => x).ToList();

    public virtual async Task<IReadOnlyList<PromotionApprovalLevelDto>> UpdateLevelsAsync(SavePromotionApprovalSetupDto input)
    {
        using var operation = unitOfWork.Begin(requiresNew: true, isTransactional: true, isolationLevel: IsolationLevel.Serializable);
        var names = (await GetRolesAsync()).ToDictionary(x => x, StringComparer.OrdinalIgnoreCase);
        var rows = new List<PromotionApprovalLevel>();
        if (input.Levels is null)
            throw new BusinessException(PromotionErrorCodes.ApprovalSetup);
        foreach (var level in input.Levels)
        {
            var name = level?.Name?.Trim();
            if (level is null || level.Order != rows.Count + 1 || name is null || name.Length is 0 or > 128 ||
                !names.TryGetValue(level.RoleName?.Trim() ?? "", out var role))
                throw new BusinessException(PromotionErrorCodes.ApprovalSetup);
            rows.Add(new(GuidGenerator.Create())
            {
                Order = level.Order, Name = name, RoleName = role, AllowSelfApproval = level.AllowSelfApproval
            });
        }

        var old = await levels.GetListAsync();
        await levels.DeleteManyAsync(old);
        await operation.SaveChangesAsync();
        if (rows.Count > 0)
            await levels.InsertManyAsync(rows);
        await operation.CompleteAsync();
        return Map(rows);
    }

    private static List<PromotionApprovalLevelDto> Map(IEnumerable<PromotionApprovalLevel> rows) =>
        rows.OrderBy(x => x.Order).Select(x => new PromotionApprovalLevelDto(x.Order, x.Name, x.RoleName,
            x.AllowSelfApproval)).ToList();
}
