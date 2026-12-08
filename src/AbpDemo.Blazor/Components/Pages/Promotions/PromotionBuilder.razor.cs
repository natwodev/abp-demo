using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using AbpDemo.Permissions;
using AbpDemo.Promotions;
using Blazorise;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Routing;
using Volo.Abp.Authorization.Permissions;

namespace AbpDemo.Blazor.Components.Pages.Promotions;

public partial class PromotionBuilder
{
    private static readonly JsonSerializerOptions PreviewOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        Converters = { new JsonStringEnumConverter() }
    };

    [Inject] private IPromotionAppService Promotions { get; set; } = default!;
    [Inject] private IPromotionLookupAppService Lookups { get; set; } = default!;
    [Inject] private IPermissionChecker Permissions { get; set; } = default!;
    [Inject] private NavigationManager Navigation { get; set; } = default!;
    [Parameter] public Guid? Id { get; set; }
    [SupplyParameterFromQuery(Name = "duplicate")] public Guid? DuplicateSource { get; set; }

    private PromotionDto? Model { get; set; }
    private EditablePromotionRule Root { get; set; } = EditablePromotionRule.Read(PromotionRules.DefaultJson);
    private DateOnly? StartDate { get; set; }
    private string Original { get; set; } = "";
    private string? Notice { get; set; }
    private bool SidebarOpen { get; set; } = true;
    private int TypeSelectVersion { get; set; }
    private bool IsOpen => Model?.Status.IsEditable() == true;
    private bool IsDeletable => Model?.Status.IsDeletable() == true;
    private bool Saved => Model is { Id: var id } && id != Guid.Empty;
    private bool Editable => IsOpen && (Saved ? CanUpdate : CanCreate);
    private bool Dirty => Model is not null && ((!Saved && Model.DuplicateSourceId.HasValue) ||
        Original != Snapshot() || StartDate != Model.FromDate);
    private bool CanCreate { get; set; }
    private bool CanUpdate { get; set; }
    private bool CanDuplicate { get; set; }
    private bool CanDelete { get; set; }
    private bool CanComplete { get; set; }
    private bool CanExport { get; set; }
    private bool CanCancel { get; set; }
    private bool CanSimulate { get; set; }
    private bool CanPresets { get; set; }
    private bool CanComment { get; set; }
    private readonly HashSet<string> EnabledDimensions = new(StringComparer.Ordinal);
    private IReadOnlyList<PromotionDimensionDto> Dimensions { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Units { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Products { get; set; } = [];
    private IReadOnlyList<PromotionLookupDto> Exclusions { get; set; } = [];
    private IReadOnlyList<PromotionBudgetLookupDto> Budgets { get; set; } = [];
    private IReadOnlyList<PromotionRuleIssueDto> Issues { get; set; } = [];
    private IReadOnlyList<PromotionPresetDto> Presets { get; set; } = [];
    private IReadOnlyList<PromotionCommentDto> Comments { get; set; } = [];
    private IReadOnlyList<PromotionHistoryDto> History { get; set; } = [];
    private bool ShowExclusions { get; set; }
    private bool ShowPresets { get; set; }
    private bool ShowSavePreset { get; set; }
    private string CommentText { get; set; } = "";
    private string PresetName { get; set; } = "";
    private string? PresetDescription { get; set; }
    private bool PresetShared { get; set; }
    private PromotionApprovalStepDto? PendingStep => Model?.Approval is { } approval
        ? approval.Steps.FirstOrDefault(step => step.SubmissionNo == approval.SubmissionNo && step.Status == PromotionApprovalStatus.Pending)
        : null;
    private int PendingStepCount => Model?.Approval is { } approval
        ? approval.Steps.Count(step => step.SubmissionNo == approval.SubmissionNo) : 0;
    private PromotionApprovalStepDto? RejectedStep => Model?.Approval is { } approval
        ? approval.Steps.FirstOrDefault(step => step.SubmissionNo == approval.SubmissionNo && step.Status == PromotionApprovalStatus.Rejected)
        : null;
    private PromotionDecisionDto? RejectingStep { get; set; }
    private string RejectionReason { get; set; } = "";

    protected override async Task OnInitializedAsync()
    {
        CanCreate = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Create);
        CanUpdate = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Update);
        CanDuplicate = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Duplicate);
        CanDelete = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Delete);
        CanComplete = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Complete);
        CanExport = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Export);
        CanCancel = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Cancel);
        CanSimulate = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Simulate);
        CanPresets = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Presets);
        CanComment = await Permissions.IsGrantedAsync(AbpDemoPermissions.Promotions.Comment);
    }

    protected override Task OnParametersSetAsync() =>
        Id.HasValue && Model?.Id == Id ? Task.CompletedTask : RunAsync(LoadPageAsync);

    private async Task LoadPageAsync()
    {
        Model = null;
        Notice = null;
        Units = await Lookups.GetUnitsAsync();
        Products = await Lookups.GetProductsAsync();
        Presets = await Promotions.GetPresetsAsync();

        var model = Id.HasValue ? await Promotions.GetAsync(Id.Value)
            : DuplicateSource is { } source ? await Promotions.GetDuplicateAsync(source)
            : await Promotions.GetNewAsync();
        await LoadModelAsync(model);
    }

    private async Task LoadModelAsync(PromotionDto model)
    {
        var dimensions = await Lookups.GetDimensionsAsync(model.PromotionType);
        var exclusions = await Lookups.GetExclusionsAsync(model.Id == Guid.Empty ? null : model.Id);
        var budgets = await Lookups.GetBudgetsAsync(model.PromoBy, model.FromDate,
            model.Id == Guid.Empty ? model.DuplicateSourceId : model.Id);
        Dimensions = dimensions;
        Budgets = budgets;
        Exclusions = exclusions;
        SetModel(model);
        await LoadAuditAsync();
    }

    private void SetModel(PromotionDto model)
    {
        Model = model;
        StartDate = model.FromDate;
        Root = EditablePromotionRule.Read(model.RuleTreeJson);
        EnableUsedDimensions();
        Issues = [];
        CommentText = "";
        ResetRejection();
        Original = Snapshot();
    }

    private async Task LoadAuditAsync()
    {
        Comments = Saved ? await Promotions.GetCommentsAsync(Model!.Id) : [];
        History = Saved ? await Promotions.GetHistoryAsync(Model!.Id) : [];
    }

    private void EnableUsedDimensions()
    {
        EnabledDimensions.Clear();
        var used = Root.Descendants().Select(x => x.Dimension).ToHashSet();
        EnabledDimensions.UnionWith(Dimensions.Where(x => used.Contains(x.Code)).Select(x => x.Code));
    }

    private string Snapshot() => JsonSerializer.Serialize(Model) + Root.ToJson();

    private string NarrativeDraft()
    {
        var draft = JsonSerializer.SerializeToNode<SavePromotionDto>(Model!)!.AsObject();
        draft[nameof(SavePromotionDto.RuleTreeJson)] = Root.ToJson();
        if (StartDate is null)
            draft[nameof(SavePromotionDto.FromDate)] = JsonSerializer.SerializeToNode(default(DateOnly));
        return draft.ToJsonString();
    }

    private string PreviewJson()
    {
        var document = JsonSerializer.SerializeToNode(Model, PreviewOptions)!.AsObject();
        document.Remove("ruleTreeJson");
        document["fromDate"] = JsonSerializer.SerializeToNode(StartDate);
        document["ruleTree"] = JsonNode.Parse(Root.ToJson());
        return document.ToJsonString(PreviewOptions);
    }

    private async Task ConfirmNavigationAsync(LocationChangingContext context)
    {
        if (Dirty && !await ConfirmAsync("PromoUI:ConfirmLeave"))
            context.PreventNavigation();
    }

    private Task NewAsync()
    {
        if (Id.HasValue || DuplicateSource.HasValue)
        {
            Navigation.NavigateTo("promotions/builder");
            return Task.CompletedTask;
        }
        return RunAsync(async () =>
        {
            if (Dirty && !await ConfirmAsync("PromoUI:ConfirmLeave"))
                return;
            Notice = null;
            await LoadModelAsync(await Promotions.GetNewAsync());
        });
    }

    private void Duplicate() => Navigation.NavigateTo($"promotions/builder?duplicate={Model!.Id}");
    private void Simulate() => Navigation.NavigateTo("promotion-simulator?includeOpen=true");

    private async Task ChangeTypeAsync(PromotionType type)
    {
        if (Model is not { } model || type == model.PromotionType)
            return;
        if (Root.HasLeaf && !await ConfirmAsync("PromoUI:ConfirmType"))
        {
            TypeSelectVersion++;
            return;
        }

        TypeSelectVersion++;
        await RunAsync(async () =>
        {
            Dimensions = await Lookups.GetDimensionsAsync(type);
            model.PromotionType = type;
            model.ApplyFor = type == PromotionType.D ? "C" : "P";
            Root = EditablePromotionRule.Read(PromotionRules.DefaultJson);
            EnabledDimensions.Clear();
            Issues = [];
        });
    }

    private Task StartDateChangedAsync()
    {
        if (StartDate is { } date && Model is { } model)
        {
            model.FromDate = date;
            if (!model.PromoEndDate)
                model.ToDate = date.AddDays(Math.Min(30, DateOnly.MaxValue.DayNumber - date.DayNumber));
        }
        return ReloadBudgetsAsync();
    }

    private Task ReloadBudgetsAsync() => RunAsync(async () =>
    {
        if (Model is not { } model)
            return;
        Budgets = StartDate is { } date ? await Lookups.GetBudgetsAsync(model.PromoBy, date) : [];
        var invalid = model.Breaks.Where(b => b.PromotionBudgetId.HasValue &&
            Budgets.All(x => x.Id != b.PromotionBudgetId)).ToList();
        foreach (var tier in invalid)
            tier.PromotionBudgetId = null;
        Notice = invalid.Count > 0 ? L["PromoUI:BudgetsCleared"].Value : null;
    });

    private void EndDateChanged()
    {
        if (Model!.PromoEndDate && StartDate is { } date)
            Model.ToDate = date == DateOnly.MaxValue ? date : date.AddDays(1);
    }

    private void SuggestionTypeChanged()
    {
        if (Model!.SuggestionThresholdType is null or ThresholdType.Never)
            Model.SuggestionThresholdValue = null;
    }

    private Task ToggleDimensionAsync(PromotionDimensionDto dimension)
    {
        if (EnabledDimensions.Remove(dimension.Code))
            return Task.CompletedTask;

        EnabledDimensions.Add(dimension.Code);
        var group = Root.Descendants().FirstOrDefault(x => x.Type == "ALL");
        if (group is null)
        {
            group = new();
            if (!Root.IsGroup || !Root.CanAdd)
            {
                group.Children.Add(Root);
                Root = group;
            }
            else
                Root.Children.Insert(0, group);
        }
        group.Children.Add(EditablePromotionRule.Predicate(dimension));
        return ValidateRulesAsync();
    }

    private Task ReplaceRootAsync(EditablePromotionRule root)
    {
        Root = root;
        return ValidateRulesAsync();
    }

    private async Task<bool> InspectRulesAsync()
    {
        var json = Root.ToJson();
        var type = Model!.PromotionType;
        var result = await Promotions.ValidateRuleAsync(new(type, json));
        if (Model.PromotionType == type && Root.ToJson() == json)
            Issues = result.Issues;
        return result.IsValid;
    }

    private async Task ValidateRulesAsync()
    {
        try
        {
            await InspectRulesAsync();
        }
        catch (Exception exception)
        {
            Error = ErrorConverter.Convert(exception).Message;
        }
    }

    private Task SaveAsync() => RunAsync(async () =>
    {
        if (Model is not { } model || !Editable)
            return;
        Notice = null;
        if (!await InspectRulesAsync())
        {
            Error = L["PromoUI:FixRules"];
            return;
        }
        if (ValidateModel(model) is { } error)
        {
            Error = error;
            return;
        }

        model.Code = model.Code.Trim().ToUpperInvariant();
        model.Description = model.Description.Trim();
        model.RuleTreeJson = Root.ToJson();
        var wasSaved = Saved;
        var updated = wasSaved ? await Promotions.UpdateAsync(model.Id, model) : await Promotions.CreateAsync(model);
        SetModel(updated);
        Notice = L["PromoUI:Saved"];
        if (!wasSaved)
            Navigation.NavigateTo($"promotions/builder/{updated.Id}");
        await LoadAuditAsync();
    });

    private string? ValidateModel(PromotionDto model)
    {
        if (string.IsNullOrWhiteSpace(model.Code) || string.IsNullOrWhiteSpace(model.Description) || StartDate is null)
            return L["PromoUI:RequiredGeneral"];
        if (model.PromoEndDate && (model.ToDate is null || model.ToDate < model.FromDate))
            return L["PromoUI:InvalidEnd"];
        if (model.Breaks.Count == 0)
            return L["PromoUI:NoBreaks"];
        foreach (var tier in model.Breaks)
        {
            if (string.IsNullOrWhiteSpace(tier.Description) || tier.BreakValue <= 0 ||
                (model.PromoBy != PromoBy.Q && tier.Discount <= 0) || (model.PromoBy == PromoBy.P && tier.Discount > 100))
                return L["PromoUI:InvalidBreak", tier.Idx];
            if (model.PromoBy is PromoBy.Q or PromoBy.AQ && (tier.FreeItems.Count == 0 ||
                tier.FreeItems.Any(x => x.ProductId == Guid.Empty || x.UomId == Guid.Empty || x.Quantity <= 0)))
                return L["PromoUI:InvalidGifts", tier.Idx];
        }
        return null;
    }

    private async Task DeleteAsync()
    {
        if (!await ConfirmAsync(Model?.Status == PromotionStatus.Cancelled ? "PromoUI:ConfirmDeleteCancelled" : "PromoUI:ConfirmDelete"))
            return;
        await RunAsync(async () =>
        {
            await Promotions.DeleteAsync(Model!.Id, Model.ConcurrencyStamp!);
            Original = Snapshot();
            StartDate = Model.FromDate;
            Navigation.NavigateTo("promotions");
        });
    }

    private Task SubmitAsync() => RunAsync(async () =>
    {
        if (Model is not { Approval: { } approval } model || !Saved || !IsOpen || !CanComplete || Dirty)
            return;
        if (approval.ConfiguredLevelCount == 0 && !await ConfirmAsync("PromoUI:ConfirmComplete"))
            return;
        await LoadModelAsync(await Promotions.SubmitAsync(model.Id, new(model.ConcurrencyStamp!)));
    });

    private Task ApproveAsync(PromotionApprovalStepDto step) => RunAsync(async () =>
    {
        if (Model?.Approval?.CanDecide == true && PendingStep?.Id == step.Id)
            await LoadModelAsync(await Promotions.ApproveAsync(Model.Id,
                new(Model.ConcurrencyStamp!, step.SubmissionNo, step.Order)));
    });

    private void OpenRejection(PromotionApprovalStepDto step)
    {
        Error = null;
        RejectionReason = "";
        RejectingStep = new(Model!.ConcurrencyStamp!, step.SubmissionNo, step.Order);
    }

    private void ResetRejection()
    {
        RejectingStep = null;
        RejectionReason = "";
    }

    private void CloseRejection()
    {
        if (Busy)
            return;
        Error = null;
        ResetRejection();
    }

    private Task CloseRejectionAsync(ModalClosingEventArgs args)
    {
        args.Cancel = Busy;
        CloseRejection();
        return Task.CompletedTask;
    }

    private Task RejectAsync() => RunAsync(async () =>
    {
        if (Model?.Approval?.CanDecide == true && RejectingStep is { } decision && !string.IsNullOrWhiteSpace(RejectionReason))
            await LoadModelAsync(await Promotions.RejectAsync(Model.Id, decision with { Comment = RejectionReason }));
    });

    private Task RecallAsync() => RunAsync(async () =>
    {
        if (Model?.Approval?.CanRecall == true)
            await LoadModelAsync(await Promotions.RecallAsync(Model.Id, new(Model.ConcurrencyStamp!)));
    });

    private Task CancelAsync() => ChangeStatusAsync("PromoUI:ConfirmCancelProgram", Promotions.CancelAsync);
    private async Task ChangeStatusAsync(string confirmation, Func<Guid, PromotionVersionDto, Task<PromotionDto>> change)
    {
        if (await ConfirmAsync(confirmation))
            await RunAsync(async () => await LoadModelAsync(await change(Model!.Id, new(Model.ConcurrencyStamp!))));
    }

    private void CloseExclusions() => ShowExclusions = false;
    private void ApplyExclusions(IReadOnlyList<PromotionLookupDto> selected)
    {
        Model!.ExcludedPromotionIds = selected.Select(x => x.Id!.Value).ToList();
        CloseExclusions();
    }

    private void Refresh() => StateHasChanged();
    private void HidePresets() => ShowPresets = false;
    private Task ClosePresetList(ModalClosingEventArgs args)
    {
        HidePresets();
        return Task.CompletedTask;
    }
    private void HideSavePreset() => ShowSavePreset = false;
    private Task CloseSavePreset(ModalClosingEventArgs args)
    {
        HideSavePreset();
        return Task.CompletedTask;
    }

    private void OpenSavePreset()
    {
        PresetName = "";
        PresetDescription = null;
        PresetShared = false;
        Error = null;
        ShowSavePreset = true;
    }

    private async Task ApplyPresetAsync(PromotionPresetDto preset)
    {
        if (preset.PromotionType != Model!.PromotionType && !await ConfirmAsync("PromoUI:ConfirmDifferentPreset"))
            return;
        Root = EditablePromotionRule.Read(preset.RuleTreeJson);
        EnableUsedDimensions();
        HidePresets();
        await ValidateRulesAsync();
    }

    private async Task DeletePresetAsync(PromotionPresetDto preset)
    {
        if (await ConfirmAsync("PromoUI:ConfirmDeletePreset"))
            await RunAsync(async () =>
            {
                await Promotions.DeletePresetAsync(preset.Id);
                Presets = await Promotions.GetPresetsAsync();
            });
    }

    private Task SavePresetAsync() => RunAsync(async () =>
    {
        if (!await InspectRulesAsync())
        {
            Error = L["PromoUI:FixRules"];
            return;
        }
        await Promotions.CreatePresetAsync(new(PresetName, PresetDescription, Model!.PromotionType, Root.ToJson(), PresetShared));
        Presets = await Promotions.GetPresetsAsync();
        HideSavePreset();
    });

    private string Actor(string? name, Guid? id) => name ?? id?.ToString() ?? L["PromoUI:System"].Value;

    private Task AddCommentAsync() => RunAsync(async () =>
    {
        if (string.IsNullOrWhiteSpace(CommentText))
            return;
        var comment = await Promotions.AddCommentAsync(Model!.Id, new(CommentText));
        Comments = Comments.Prepend(comment).ToList();
        CommentText = "";
    });
}
