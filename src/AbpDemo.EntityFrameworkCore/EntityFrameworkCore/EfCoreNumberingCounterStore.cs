using System;
using System.Linq;
using System.Threading.Tasks;
using AbpDemo.Numbering;
using Microsoft.EntityFrameworkCore;
using Volo.Abp.DependencyInjection;
using Volo.Abp.EntityFrameworkCore;
using Volo.Abp.Guids;

namespace AbpDemo.EntityFrameworkCore;

[ExposeServices(typeof(INumberingCounterStore))]
public class EfCoreNumberingCounterStore(IDbContextProvider<AbpDemoDbContext> context, IGuidGenerator guids)
    : INumberingCounterStore, ITransientDependency
{
    public async Task LockAsync()
    {
        var db = await context.GetDbContextAsync();
        // Giao dịch Serializable của PostgreSQL chụp dữ liệu ở câu SELECT/ghi đầu tiên. Khoá bảng không chụp, nên
        // người chờ khoá sẽ thấy số mà người trước vừa lưu thay vì bị báo «could not serialize access».
        // SQLite (bài kiểm) vốn chỉ cho một người ghi nên không cần.
        if (db.Database.IsNpgsql())
            await db.Database.ExecuteSqlRawAsync("""LOCK TABLE "AppNumberingCounter" IN SHARE ROW EXCLUSIVE MODE""");
    }

    public async Task<long?> NextAsync(Guid sequenceId, string scopeKey, string periodKey, long start, long step, long max)
    {
        var db = await context.GetDbContextAsync();
        var id = guids.Create();
        // Một câu duy nhất, chạy được trên PostgreSQL lẫn SQLite. Vượt dải thì không cập nhật và không trả dòng nào.
        var issued = await db.Database.SqlQuery<long>($"""
            INSERT INTO "AppNumberingCounter" ("Id", "NumberingSequenceId", "ScopeKey", "PeriodKey", "LastNumber")
            VALUES ({id}, {sequenceId}, {scopeKey}, {periodKey}, {start})
            ON CONFLICT ("NumberingSequenceId", "ScopeKey", "PeriodKey")
            DO UPDATE SET "LastNumber" = "AppNumberingCounter"."LastNumber" + {step}
            WHERE "AppNumberingCounter"."LastNumber" + {step} <= {max}
            RETURNING "LastNumber" AS "Value"
            """).ToListAsync();
        return issued.Count == 0 ? null : issued.Single();
    }
}
