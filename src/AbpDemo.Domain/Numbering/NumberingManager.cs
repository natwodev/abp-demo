using System;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.Domain.Services;

namespace AbpDemo.Numbering;

public interface INumberingCounterStore
{
    /// <summary>
    /// Gọi trước mọi câu đọc/ghi của giao dịch sắp cấp số, để những người lưu cùng lúc xếp hàng thay vì báo xung đột.
    /// </summary>
    Task LockAsync();

    /// <summary>Tăng số chạy bằng một câu SQL trong giao dịch hiện tại. Trả null khi số kế tiếp vượt <paramref name="max"/>.</summary>
    Task<long?> NextAsync(Guid sequenceId, string scopeKey, string periodKey, long start, long step, long max);
}

public sealed record IssuedNumber(string Text, long Number, NumberingSequence Sequence)
{
    public bool NearlyExhausted => Sequence.WarningNumber is { } warning && Number >= warning;
}

public class NumberingManager(
    IRepository<NumberingSequence, Guid> sequences,
    INumberingCounterStore counters) : DomainService
{
    public Task LockAsync() => counters.LockAsync();

    /// <summary>
    /// Cấp số cho một chứng từ sắp lưu. Kỳ tính theo ngày chứng từ. Số đã có chứng từ dùng thì bỏ qua.
    /// Phải gọi trong cùng giao dịch với việc lưu chứng từ.
    /// </summary>
    public async Task<IssuedNumber> IssueAsync(Guid? sequenceId, Guid distributorId, string distributorCode, DateOnly date,
        Func<string, Task<bool>> isTaken)
    {
        var sequence = sequenceId is { } id
            ? await sequences.FindAsync(id)
            : await sequences.FindAsync(x => x.Code == NumberingFormat.DefaultCode);
        if (sequence is null)
            throw new BusinessException(NumberingErrorCodes.Missing).WithData("Code", NumberingFormat.DefaultCode);
        if (!sequence.IsActive)
            throw new BusinessException(NumberingErrorCodes.Inactive).WithData("Name", sequence.Name);

        var scope = sequence.ScopeKey(distributorId);
        var period = NumberingFormat.PeriodKey(sequence.Reset, date);
        for (var skipped = 0; skipped <= NumberingFormat.MaxSkips; skipped++)
        {
            var number = await counters.NextAsync(sequence.Id, scope, period, sequence.StartNumber, sequence.Step, sequence.MaxNumber)
                ?? throw new BusinessException(NumberingErrorCodes.Exhausted)
                    .WithData("Name", sequence.Name).WithData("Max", sequence.MaxNumber);
            var text = sequence.Format(number, date, distributorCode);
            if (text.Length > NumberingFormat.MaxNumberLength)
                throw new BusinessException(NumberingErrorCodes.NumberLength)
                    .WithData("Name", sequence.Name).WithData("Max", NumberingFormat.MaxNumberLength);
            if (!await isTaken(text))
                return new(text, number, sequence);
        }

        throw new BusinessException(NumberingErrorCodes.Collision)
            .WithData("Name", sequence.Name).WithData("Max", NumberingFormat.MaxSkips);
    }
}
