using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using AbpDemo.Blazor.Components.Pages.Promotions;
using AbpDemo.Catalog;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.JSInterop;
using Volo.Abp.Application.Dtos;

namespace AbpDemo.Blazor.Components.Pages.Catalog;

/// <summary>Trạng thái chung của một màn Danh mục mà khung <c>CatalogScreen</c> cần đọc.</summary>
public abstract class CatalogPageBase : PromotionUiComponent
{
    public const int PageSize = 20;

    public bool IsBusy => Busy;
    public string? Failure => Error;
    public string? Notice { get; protected set; }
    public string? Search { get; set; }
    public int Skip { get; protected set; }
    public long Total { get; protected set; }
    public bool CanCreate { get; protected set; }
    public bool CanUpdate { get; protected set; }
    public bool CanDelete { get; protected set; }
    public abstract bool Editing { get; }
    public abstract bool IsNew { get; }

    public abstract Task LoadAsync(int skip);
    public abstract void Add();
    public abstract Task SubmitAsync();
    public abstract void CloseForm();
}

/// <summary>Danh sách có tìm kiếm, phân trang, thêm, sửa và xoá. Mỗi màn chỉ khai cột và ô nhập.</summary>
public abstract class CatalogPage<TItem, TDraft> : CatalogPageBase where TDraft : class
{
    [Inject] private IAuthorizationService Permissions { get; set; } = default!;

    protected IReadOnlyList<TItem> Items { get; private set; } = [];
    protected TDraft? Draft { get; private set; }
    protected Guid? EditingId { get; private set; }
    public override bool Editing => Draft is not null;
    public override bool IsNew => EditingId is null;

    /// <summary>Tên quyền xem; quyền thêm, sửa, xoá là tên này thêm đuôi.</summary>
    protected abstract string Permission { get; }
    protected abstract Task<PagedResultDto<TItem>> FetchAsync(CatalogListInput input);
    protected abstract TDraft NewDraft();
    protected abstract TDraft DraftOf(TItem item);
    protected abstract Task StoreAsync(Guid? id, TDraft draft);
    protected abstract Task RemoveAsync(Guid id);
    protected virtual Task PrepareAsync() => Task.CompletedTask;

    protected override Task OnInitializedAsync() => RunAsync(async () =>
    {
        CanCreate = await Permissions.IsGrantedAsync(Permission + ".Create");
        CanUpdate = await Permissions.IsGrantedAsync(Permission + ".Update");
        CanDelete = await Permissions.IsGrantedAsync(Permission + ".Delete");
        await PrepareAsync();
        await ReadAsync(0);
    });

    public override Task LoadAsync(int skip)
    {
        Notice = null;
        return RunAsync(() => ReadAsync(skip));
    }

    private async Task ReadAsync(int skip)
    {
        var page = await FetchAsync(new() { Search = Search, SkipCount = skip, MaxResultCount = PageSize });
        // Xoá dòng cuối của trang thì lùi về trang trước.
        if (page.Items.Count == 0 && skip > 0)
        {
            await ReadAsync(Math.Max(0, skip - PageSize));
            return;
        }
        Items = page.Items;
        Total = page.TotalCount;
        Skip = skip;
    }

    public override void Add() => Open(null, NewDraft());
    protected void Edit(Guid id, TItem item) => Open(id, DraftOf(item));

    private void Open(Guid? id, TDraft draft)
    {
        EditingId = id;
        Draft = draft;
        Notice = Error = null;
    }

    public override void CloseForm()
    {
        Draft = null;
        Error = null;
    }

    public override Task SubmitAsync() => RunAsync(async () =>
    {
        if (Draft is not { } draft)
            return;
        await StoreAsync(EditingId, draft);
        Draft = null;
        Notice = L["CatalogUI:Saved"];
        await ReadAsync(Skip);
    });

    protected async Task DeleteAsync(Guid id, string name)
    {
        if (Busy || !await Browser.InvokeAsync<bool>("confirm", L["CatalogUI:ConfirmDelete", name].Value))
            return;
        Notice = null;
        await RunAsync(async () =>
        {
            await RemoveAsync(id);
            Notice = L["CatalogUI:Deleted"];
            await ReadAsync(Skip);
        });
    }
}
