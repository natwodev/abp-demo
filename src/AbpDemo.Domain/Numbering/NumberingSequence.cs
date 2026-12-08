using System;
using Volo.Abp.Domain.Entities;

namespace AbpDemo.Numbering;

/// <summary>Một bộ đánh số chứng từ: mẫu tiền tố, độ dài phần số và cách đếm lại.</summary>
public class NumberingSequence(Guid id) : Entity<Guid>(id)
{
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Template { get; set; } = "";
    public int Digits { get; set; } = 5;
    public long StartNumber { get; set; } = 1;
    public long Step { get; set; } = 1;
    public NumberingReset Reset { get; set; }
    public bool PerDistributor { get; set; }
    /// <summary>Từ số này trở đi thì nhắc sắp hết số; không chặn việc cấp.</summary>
    public long? WarningNumber { get; set; }
    public bool IsActive { get; set; } = true;

    public long MaxNumber => NumberingFormat.MaxNumber(Digits);
    public string ScopeKey(Guid distributorId) => PerDistributor ? distributorId.ToString("N") : "";
    public string Format(long number, DateOnly date, string distributorCode) =>
        NumberingFormat.Format(Template, Digits, number, date, distributorCode);
}

/// <summary>Số đã cấp gần nhất của một bộ trong một phạm vi (nhà phân phối) và một kỳ.</summary>
public class NumberingCounter(Guid id) : Entity<Guid>(id)
{
    public Guid NumberingSequenceId { get; set; }
    public string ScopeKey { get; set; } = "";
    public string PeriodKey { get; set; } = "";
    public long LastNumber { get; set; }
}
