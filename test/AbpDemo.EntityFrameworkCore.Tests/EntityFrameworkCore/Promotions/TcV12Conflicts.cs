using System;
using System.Data.Common;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Catalog;
using AbpDemo.Promotions;
using AbpDemo.Sales;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;
using Volo.Abp.Uow;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

// Chen một việc vào đúng lúc yêu cầu đang chạy sắp lưu (sau khi nó đã đọc và kiểm tra xong), hoặc giả lỗi cơ sở dữ liệu
// huỷ giao dịch vì có người ghi chen. Dựng lại đúng thứ tự xen kẽ đó mà không phụ thuộc may rủi.
public sealed class TcV12ConflictInterceptor : SaveChangesInterceptor
{
    private (Func<ChangeTracker, bool> When, Func<Task> Action)? _next;

    public void RunBeforeNextSave(Func<ChangeTracker, bool> when, Func<Task> competitor) => _next = (when, competitor);

    public void FailNextSave(Func<ChangeTracker, bool> when) =>
        _next = (when, () => throw new DbUpdateException("V12 simulated write conflict", new SerializationFailure()));

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_next is { } next && next.When(eventData.Context!.ChangeTracker))
        {
            _next = null;
            await next.Action();
        }
        return result;
    }

    // Lỗi PostgreSQL trả cho giao dịch tuần tự hoá thua cuộc.
    private sealed class SerializationFailure() : DbException("could not serialize access due to concurrent update")
    {
        public override string SqlState => "40001";
    }
}

[DependsOn(typeof(TcT4SerializableTestModule))]
public class TcV12ConflictModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        var interceptor = new TcV12ConflictInterceptor();
        context.Services.AddSingleton(interceptor);
        Configure<AbpDbContextOptions>(options => options.Configure<AbpDemoDbContext>(db =>
        {
            db.UseSqlite();
            db.DbContextOptions.AddInterceptors(interceptor);
        }));
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcV12OrderConflict : TcT4OrderFlowBase<TcV12ConflictModule>
{
    [Fact]
    public async Task T4_047_Confirmation_aborted_by_a_concurrent_budget_write_asks_for_review_and_keeps_the_draft()
    {
        var offer = await ConfigureDiscountAsync();
        var input = await InputAsync("SP015", "HOP", 1, 400_000);
        var draft = await SaveAsync(input);
        var quote = await Orders.PreviewAsync(input);
        Assert.Equal(30_000m, quote.Simulation.DiscountTotal);
        // Cơ sở dữ liệu huỷ giao dịch đúng lúc ghi khoản trừ ngân sách, như khi người khác vừa sửa ngân sách đó.
        GetRequiredService<TcV12ConflictInterceptor>().FailNextSave(changes =>
            changes.Entries<PromotionBudget>().Any(x => x.State == EntityState.Modified));

        var reply = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(draft, input, quote));

        Assert.Null(reply.Order);
        var review = reply.Review;
        Assert.NotNull(review);
        Assert.Equal(30_000m, review.Simulation.DiscountTotal);
        var kept = await Orders.GetAsync(draft.Header.Id);
        Assert.Equal(SalesOrderStatus.Draft, kept.Header.Status);
        Assert.Equal(Assert.Single(draft.Lines).Id, Assert.Single(kept.Lines).Id);
        Assert.Empty(kept.Discounts);
        Assert.Empty(kept.Logs);
        var budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((0m, 100_000m), (budget.Budget.Used, budget.Budget.Remaining));
        Assert.Empty(budget.History);

        // Xem lại rồi bấm xác nhận lần nữa thì đơn được xác nhận, ngân sách bị trừ đúng một lần.
        var again = await Orders.ConfirmOrderAsync(draft.Header.Id, Confirmation(kept, input, review));
        Assert.Equal(SalesOrderStatus.Confirmed, again.Order!.Header.Status);
        budget = await Budgets.GetAsync(offer.BudgetId);
        Assert.Equal((30_000m, 70_000m), (budget.Budget.Used, budget.Budget.Remaining));
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcV12CatalogConflict : AbpDemoTestBase<TcV12ConflictModule>
{
    private IOrderTypeAppService Types => GetRequiredService<IOrderTypeAppService>();
    private IDistributorAppService Distributors => GetRequiredService<IDistributorAppService>();
    private ICustomerAppService Customers => GetRequiredService<ICustomerAppService>();

    [Fact]
    public async Task T5_059_Losing_an_order_type_code_race_reports_that_the_code_exists()
    {
        OrderTypeDto? winner = null;
        RunBefore<OrderType>(EntityState.Added,
            async () => winner = await Types.CreateAsync(new() { Code = "LDC-DONGTHOI", Name = "Người trước" }));

        var error = await Assert.ThrowsAsync<BusinessException>(
            () => Types.CreateAsync(new() { Code = " ldc-dongthoi ", Name = "Người sau" }));

        Assert.Equal(CatalogErrorCodes.CodeExists, error.Code);
        Assert.Equal("LDC-DONGTHOI", error.Data["Code"]);
        var stored = Assert.Single((await Types.GetListAsync(new() { Search = "LDC-DONGTHOI" })).Items);
        Assert.Equal((winner!.Id, "Người trước"), (stored.Id, stored.Name));
    }

    [Fact]
    public async Task T5_059_Losing_a_distributor_or_customer_code_race_reports_that_the_code_exists()
    {
        DistributorDto? distributor = null;
        RunBefore<Company>(EntityState.Added,
            async () => distributor = await Distributors.CreateAsync(new() { Code = "NPP-DONGTHOI", Name = "Người trước" }));
        var error = await Assert.ThrowsAsync<BusinessException>(
            () => Distributors.CreateAsync(new() { Code = "npp-dongthoi", Name = "Người sau" }));
        Assert.Equal(CatalogErrorCodes.CodeExists, error.Code);
        Assert.Equal(distributor!.Id, Assert.Single((await Distributors.GetListAsync(new() { Search = "NPP-DONGTHOI" })).Items).Id);

        var lookups = await Customers.GetLookupsAsync();
        var customer = new SaveCustomerDto
        {
            Code = "KH-DONGTHOI", Name = "Khách cùng mã", CompanyId = lookups.Companies.Single(x => x.Code == "NPP1").Id!.Value,
            CustomerClassId = lookups.CustomerClasses[0].Id!.Value, SalesChannelId = lookups.SalesChannels[0].Id!.Value,
            TerritoryId = lookups.Territories[0].Id!.Value
        };
        CustomerDto? early = null;
        RunBefore<Customer>(EntityState.Added, async () => early = await Customers.CreateAsync(customer));
        error = await Assert.ThrowsAsync<BusinessException>(() => Customers.CreateAsync(customer));
        Assert.Equal(CatalogErrorCodes.CodeExists, error.Code);
        Assert.Equal(early!.Id, Assert.Single((await Customers.GetListAsync(new() { Search = "KH-DONGTHOI" })).Items).Id);
    }

    [Fact]
    public async Task T5_058_Losing_a_default_order_type_race_names_the_winner_and_keeps_one_default()
    {
        var first = await Types.CreateAsync(new() { Code = "LDA-MACDINH", Name = "Loại A" });
        var second = await Types.CreateAsync(new() { Code = "LDB-MACDINH", Name = "Loại B" });
        var previous = Assert.Single((await Types.GetListAsync(new())).Items, x => x.IsDefault);
        Assert.DoesNotContain(previous.Id, new[] { first.Id, second.Id });
        // Người kia đặt loại A làm mặc định ngay sau khi người này đã đọc loại mặc định cũ.
        RunBefore<OrderType>(EntityState.Modified, () => Types.UpdateAsync(first.Id, Default(first)));

        var error = await Assert.ThrowsAsync<BusinessException>(() => Types.UpdateAsync(second.Id, Default(second)));

        Assert.Equal(CatalogErrorCodes.DefaultTypeChanged, error.Code);
        Assert.Equal("Loại A", error.Data["Name"]);
        Assert.Equal(first.Id, Assert.Single((await Types.GetListAsync(new())).Items, x => x.IsDefault).Id);
    }

    private static SaveOrderTypeDto Default(OrderTypeDto type) => new()
    {
        Code = type.Code, Name = type.Name, ApplyPromotion = type.ApplyPromotion, IsActive = true, IsDefault = true
    };

    // Yêu cầu kia chạy trọn (đơn vị công việc riêng) ngay trước lần lưu kế tiếp có dòng T ở trạng thái đã cho.
    private void RunBefore<T>(EntityState state, Func<Task> competitor) where T : class =>
        GetRequiredService<TcV12ConflictInterceptor>().RunBeforeNextSave(
            changes => changes.Entries<T>().Any(x => x.State == state), async () =>
            {
                using var unit = GetRequiredService<IUnitOfWorkManager>().Begin(requiresNew: true);
                await competitor();
                await unit.CompleteAsync();
            });
}
