using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Modularity;
using Volo.Abp.Uow;
using Xunit;

namespace AbpDemo.EntityFrameworkCore.Promotions;

// Chạy trọn một yêu cầu khác ngay trước khi yêu cầu đang chạy chèn CTKM của nó, tức là sau khi cả hai
// đã qua bước kiểm tra trùng mã. Dựng lại đúng thứ tự xen kẽ đó mà không phụ thuộc vào may rủi.
public sealed class TcT1RaceInterceptor : SaveChangesInterceptor
{
    private Func<Task>? _competitor;

    public void RunBeforeNextProgramInsert(Func<Task> competitor) => _competitor = competitor;

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
        InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        if (_competitor is { } competitor && eventData.Context!.ChangeTracker.Entries<PromotionProgram>()
                .Any(x => x.State == EntityState.Added))
        {
            _competitor = null;
            await competitor();
        }
        return result;
    }
}

[DependsOn(typeof(AbpDemoEntityFrameworkCoreTestModule))]
public class TcT1RaceModule : AbpModule
{
    public override void ConfigureServices(ServiceConfigurationContext context)
    {
        var interceptor = new TcT1RaceInterceptor();
        context.Services.AddSingleton(interceptor);
        Configure<AbpDbContextOptions>(options => options.Configure<AbpDemoDbContext>(db =>
        {
            db.UseSqlite();
            db.DbContextOptions.AddInterceptors(interceptor);
        }));
    }
}

[Collection(AbpDemoTestConsts.CollectionDefinitionName)]
public class TcT1Concurrency : AbpDemoTestBase<TcT1RaceModule>
{
    [Fact]
    public async Task T1_260_Losing_a_duplicate_code_race_reports_that_the_code_is_taken()
    {
        var programs = GetRequiredService<IPromotionAppService>();
        var late = TcT1PromotionTests.Draft("T1-260");
        late.Code = " t1-dongthoi ";
        var early = TcT1PromotionTests.Draft("T1-260");
        early.Code = "T1-DONGTHOI";
        early.Breaks[0].BreakValue = 200_000m;
        var tiersBefore = await WithUnitOfWorkAsync(() => GetRequiredService<IRepository<PromotionBreak, Guid>>().GetCountAsync());

        PromotionDto? winner = null;
        GetRequiredService<TcT1RaceInterceptor>().RunBeforeNextProgramInsert(async () =>
        {
            using var unit = GetRequiredService<IUnitOfWorkManager>().Begin(requiresNew: true);
            winner = await programs.CreateAsync(early);
            await unit.CompleteAsync();
        });

        var error = await Record.ExceptionAsync(() => programs.CreateAsync(late));

        Assert.NotNull(winner);
        await WithUnitOfWorkAsync(async () =>
        {
            var tiers = GetRequiredService<IRepository<PromotionBreak, Guid>>();
            var stored = Assert.Single(await GetRequiredService<IRepository<PromotionProgram, Guid>>()
                .GetListAsync(x => x.Code == "T1-DONGTHOI"));
            Assert.Equal(winner.Id, stored.Id);
            Assert.Equal(200_000m, Assert.Single(await tiers.GetListAsync(x => x.PromotionProgramId == stored.Id)).BreakValue);
            Assert.Equal(tiersBefore + 1, await tiers.GetCountAsync());
        });
        var refused = Assert.IsType<BusinessException>(error);
        Assert.Equal(PromotionErrorCodes.PromotionCodeExists, refused.Code);
    }
}
