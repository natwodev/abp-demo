using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Localization;
using AbpDemo.Permissions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.Extensions.Localization;
using Volo.Abp;
using Volo.Abp.Auditing;
using Volo.Abp.Content;
using Volo.Abp.Localization;
using Volo.Abp.Uow;

namespace AbpDemo.Promotions;

public partial class PromotionAppService
{
    [RemoteService(false)]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    public virtual Task<IRemoteStreamContent> GetTemplateAsync() => ExportWorkbookAsync([], "mau-khuyen-mai.xlsx");

    [RemoteService(false)]
    [Authorize(AbpDemoPermissions.Promotions.Export)]
    public virtual async Task<IRemoteStreamContent> ExportAsync(PromotionListInput input)
    {
        var query = await FilterProgramsAsync(input);
        var programs = await AsyncExecuter.ToListAsync(query.OrderBy(x => x.Code).Take(500));
        return await ExportWorkbookAsync(programs, "chuong-trinh-khuyen-mai.xlsx");
    }

    [RemoteService(false)]
    [Authorize(AbpDemoPermissions.Promotions.Export)]
    public virtual async Task<IRemoteStreamContent> ExportOneAsync(Guid id) =>
        await ExportWorkbookAsync([await Repository<PromotionProgram>().GetAsync(id)], "chuong-trinh-khuyen-mai.xlsx");

    [RemoteService(false)]
    [DisableAuditing]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    public virtual Task<PromotionExcelResultDto> CheckImportAsync(PromotionExcelInput input, CancellationToken cancellationToken = default) =>
        ProcessWorkbookAsync(input, commit: false, cancellationToken);

    [RemoteService(false)]
    [DisableAuditing]
    [Authorize(AbpDemoPermissions.Promotions.Import)]
    public virtual async Task<PromotionExcelResultDto> ImportAsync(PromotionExcelInput input, CancellationToken cancellationToken = default)
    {
        var unitOfWork = LazyServiceProvider.LazyGetRequiredService<IUnitOfWorkManager>();
        using var operation = unitOfWork.Begin(requiresNew: true, isTransactional: true, isolationLevel: IsolationLevel.Serializable);
        var result = await ProcessWorkbookAsync(input, commit: true, cancellationToken);
        await operation.CompleteAsync(cancellationToken);
        return result;
    }

    private async Task<IRemoteStreamContent> ExportWorkbookAsync(IEnumerable<PromotionProgram> programs, string filename)
    {
        using var culture = CultureHelper.Use("vi");
        var refs = await LazyServiceProvider.LazyGetRequiredService<PromotionReferenceLoader>().LoadAsync(includeRules: true);
        var rows = programs.ToList();
        var ids = rows.Select(x => x.Id).ToArray();
        var breaks = (await Repository<PromotionBreak>().GetListAsync(x => ids.Contains(x.PromotionProgramId)))
            .ToLookup(x => x.PromotionProgramId);
        var gifts = (await Repository<PromotionFreeItem>().GetListAsync(x => ids.Contains(x.PromotionProgramId)))
            .ToLookup(x => x.PromotionProgramId);
        var exclusions = (await Repository<PromotionExclusion>().GetListAsync(x => ids.Contains(x.PromotionProgramId)))
            .ToLookup(x => x.PromotionProgramId);
        var dtos = rows.Select(x => PromotionMapping.ToDto(x, breaks[x.Id], gifts[x.Id],
            exclusions[x.Id].Select(y => y.ExcludedPromotionProgramId)));
        return Workbook(refs).Write(dtos, p => DescribeDraft(p, refs), filename);
    }

    private async Task<PromotionExcelResultDto> ProcessWorkbookAsync(PromotionExcelInput request, bool commit, CancellationToken token)
    {
        using var culture = CultureHelper.Use("vi");
        if (request.File is null || !string.Equals(Path.GetExtension(request.File.FileName), ".xlsx", StringComparison.OrdinalIgnoreCase))
            return FileError("FileType");

        MemoryStream content;
        try { content = await PromotionFile.ReadAsync(request.File, "AbpDemo:ExcelFileSize", token); }
        catch (BusinessException) { return FileError("FileSize"); }
        using var file = content;
        var refs = await LazyServiceProvider.LazyGetRequiredService<PromotionReferenceLoader>().LoadAsync(includeRules: true);
        var workbook = Workbook(refs);
        var read = workbook.Read(file);
        if (read.Drafts.Count == 0)
            return read.ToResult();

        var codes = read.Drafts.Select(x => NormalizeCode(x.Input.Code)).Distinct().ToArray();
        var programs = Repository<PromotionProgram>();
        var existing = (await programs.GetListAsync(x => codes.Contains(x.Code), cancellationToken: token))
            .ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);
        var plans = new List<ImportPlan>();
        var byKey = new Dictionary<string, ImportPlan>(StringComparer.OrdinalIgnoreCase);
        var byCode = new Dictionary<string, ImportPlan>(StringComparer.OrdinalIgnoreCase);
        foreach (var draft in read.Drafts)
        {
            var code = NormalizeCode(draft.Input.Code);
            var target = existing.GetValueOrDefault(code);
            var program = new PromotionProgram(target?.Id ?? GuidGenerator.Create());
            var plan = new ImportPlan(draft, target, program);
            if (!byCode.TryAdd(code, plan))
            {
                workbook.AddCodeIssue(read, draft, "Duplicate");
                continue;
            }
            byKey.Add(draft.Key, plan);
            if (target is not null && (!request.OverwriteOpen || !target.Status.IsEditable()))
            {
                workbook.AddCodeIssue(read, draft, target.Status.IsEditable() ? "CodeExists" : "Locked");
                continue;
            }
            plans.Add(plan);
        }

        var newIds = plans.Where(x => x.Target is null).Select(x => x.Program.Id).ToHashSet();
        foreach (var plan in plans)
        {
            var draft = plan.Draft;
            foreach (var (code, row) in draft.Exclusions)
            {
                var inFile = byKey.GetValueOrDefault(code) ?? byCode.GetValueOrDefault(code);
                var id = inFile?.Program.Id ?? refs.Find("PROMOTION", code)?.Id;
                if (id is null || id == plan.Program.Id)
                    workbook.AddExclusionIssue(read, row);
                else
                    plan.Exclusions.Add(id.Value);
            }

            if (draft.HasRowErrors)
                continue;
            PromotionMapping.Apply(draft.Input, plan.Program);
            (plan.Breaks, plan.Gifts) = BuildDetails(plan.Program.Id, draft.Input);
            try
            {
                plan.Validation = await manager.ValidateDraftAsync(plan.Program, draft.Input.RuleTreeJson,
                    plan.Breaks, plan.Gifts, plan.Exclusions, newIds);
                var tree = JsonSerializer.Deserialize<RuleTree>(plan.Validation.RuleTreeJson, PromotionRules.Json);
                if (!PromotionRules.HasConditions(tree?.Root))
                    workbook.AddNoConditionWarning(read, draft, plan.Program.Code);
            }
            catch (BusinessException ex)
            {
                var code = ex.Code ?? "AbpDemo:PromotionFields";
                if ((read.HasOrphanGiftRows && code == PromotionErrorCodes.PromotionBreakGiftRequired) ||
                    (read.HasOrphanTierRows && code == PromotionErrorCodes.PromotionBreakRequired))
                    continue;
                var message = L[code].Value;
                foreach (System.Collections.DictionaryEntry item in ex.Data)
                    message = message.Replace("{" + item.Key + "}", Convert.ToString(item.Value, CultureInfo.InvariantCulture));
                workbook.AddBusinessIssue(read, draft, code, message,
                    (ex.Data["Tier"] as int?) ?? (ex.Data["Idx"] as int?), ex.Data["Idx"] as int?, ex.Data["Path"] as string,
                    ex.Data["Field"] as string);
            }
        }
        if (read.ErrorCount > 0 || !commit)
            return read.ToResult();

        // Allocate all program IDs before writing detail rows, including mutual exclusions within this workbook.
        var newPrograms = plans.Where(x => x.Target is null).Select(x => x.Program).ToList();
        if (newPrograms.Count > 0)
        {
            await ReportingTakenCodeAsync(newPrograms, async () =>
            {
                await programs.InsertManyAsync(newPrograms, cancellationToken: token);
                await CurrentUnitOfWork!.SaveChangesAsync(token);
            });
        }

        foreach (var plan in plans)
        {
            var destination = plan.Target ?? plan.Program;
            if (plan.Target is not null)
            {
                var normalized = plan.Program;
                PromotionMapping.Apply(plan.Draft.Input, destination);
                destination.Code = normalized.Code;
                destination.Description = normalized.Description;
                destination.ExclusivityGroupCode = normalized.ExclusivityGroupCode;
                destination.ToDate = normalized.ToDate;
                destination.ReopenImportedDraft();
            }
            await manager.SaveDetailsAsync(destination, plan.Breaks, plan.Gifts, plan.Exclusions, plan.Validation!,
                replace: plan.Target is not null);
            await RecordAsync(destination.Id, plan.Target is null ? PromotionAction.Created : PromotionAction.Updated);
        }
        await CurrentUnitOfWork!.SaveChangesAsync(token);
        return read.ToResult(plans.Count);
    }

    private PromotionWorkbook Workbook(PromotionReferences refs) =>
        new(LazyServiceProvider.LazyGetRequiredService<IStringLocalizer<AbpDemoResource>>(), refs);

    private PromotionExcelResultDto FileError(string key) =>
        new(0, 0, 1, [new(L["Excel:Sheet:Programs"], null, null, L["Excel:" + key])]);

    private static string NormalizeCode(string code) => code.Trim().ToUpperInvariant();

    private sealed record ImportPlan(WorkbookDraft Draft, PromotionProgram? Target, PromotionProgram Program)
    {
        public HashSet<Guid> Exclusions { get; } = [];
        public List<PromotionBreak> Breaks { get; set; } = [];
        public List<PromotionFreeItem> Gifts { get; set; } = [];
        public ValidatedPromotionDraft? Validation { get; set; }
    }
}
