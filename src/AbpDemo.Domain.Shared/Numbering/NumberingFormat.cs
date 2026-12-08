using System;
using System.Globalization;
using System.Text.RegularExpressions;

namespace AbpDemo.Numbering;

/// <summary>Bộ đánh số đếm lại từ đầu theo kỳ nào.</summary>
public enum NumberingReset
{
    None,
    Year,
    Month,
    Day
}

public static class NumberingErrorCodes
{
    public const string Prefix = "AbpDemo:";
    public const string Fields = Prefix + "NumberingFields";
    public const string TemplateLength = Prefix + "NumberingTemplateLength";
    public const string TemplateCharacter = Prefix + "NumberingTemplateCharacter";
    public const string TemplateToken = Prefix + "NumberingTemplateToken";
    public const string Digits = Prefix + "NumberingDigits";
    public const string Range = Prefix + "NumberingRange";
    public const string WarningRange = Prefix + "NumberingWarningRange";
    public const string YearRequired = Prefix + "NumberingYearRequired";
    public const string MonthRequired = Prefix + "NumberingMonthRequired";
    public const string DayRequired = Prefix + "NumberingDayRequired";
    public const string DistributorRequired = Prefix + "NumberingDistributorRequired";
    public const string TooLong = Prefix + "NumberingTooLong";
    public const string Missing = Prefix + "NumberingMissing";
    public const string Inactive = Prefix + "NumberingInactive";
    public const string Exhausted = Prefix + "NumberingExhausted";
    public const string Collision = Prefix + "NumberingCollision";
    public const string NumberLength = Prefix + "NumberingNumberLength";
    public const string DefaultLocked = Prefix + "NumberingDefaultLocked";
}

/// <summary>Một lỗi cấu hình: mã lỗi để dịch và giá trị đi kèm câu thông báo.</summary>
public sealed record NumberingIssue(string Code, string Key = "", object? Value = null);

/// <summary>Luật ghép số dùng chung cho máy chủ và dòng xem trước trên màn.</summary>
public static partial class NumberingFormat
{
    /// <summary>Bộ dùng khi loại đơn không chọn bộ đánh số riêng.</summary>
    public const string DefaultCode = "DH";
    public const int MaxCodeLength = 32;
    public const int MaxNameLength = 128;
    public const int MaxTemplateLength = 64;
    public const int MinDigits = 3;
    public const int MaxDigits = 10;
    /// <summary>Số chứng từ dài nhất lưu được.</summary>
    public const int MaxNumberLength = 128;
    /// <summary>Mã nhà phân phối dài nhất, dùng để tính độ dài tệ nhất của {NPP}.</summary>
    public const int MaxDistributorLength = 32;
    /// <summary>Số đã có chứng từ dùng thì nhảy tiếp tối đa chừng này lần.</summary>
    public const int MaxSkips = 50;

    private const string Year = "{YYYY}";
    private const string ShortYear = "{YY}";
    private const string Month = "{MM}";
    private const string Day = "{DD}";
    private const string Distributor = "{NPP}";

    [GeneratedRegex(@"\{[^{}]*\}")]
    private static partial Regex Tokens();

    public static string NormalizeTemplate(string? template) => template?.Trim().ToUpperInvariant() ?? "";

    public static long MaxNumber(int digits)
    {
        var max = 1L;
        for (var i = 0; i < Math.Clamp(digits, 0, MaxDigits); i++)
            max *= 10;
        return max - 1;
    }

    /// <summary>Khoá kỳ của một ngày chứng từ; rỗng khi không đếm lại.</summary>
    public static string PeriodKey(NumberingReset reset, DateOnly date) => reset switch
    {
        NumberingReset.Year => date.ToString("yyyy", CultureInfo.InvariantCulture),
        NumberingReset.Month => date.ToString("yyyyMM", CultureInfo.InvariantCulture),
        NumberingReset.Day => date.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
        _ => ""
    };

    public static string Format(string template, int digits, long number, DateOnly date, string distributorCode) =>
        Tokens().Replace(template, match => match.Value switch
        {
            Year => date.ToString("yyyy", CultureInfo.InvariantCulture),
            ShortYear => date.ToString("yy", CultureInfo.InvariantCulture),
            Month => date.ToString("MM", CultureInfo.InvariantCulture),
            Day => date.ToString("dd", CultureInfo.InvariantCulture),
            Distributor => distributorCode,
            _ => match.Value
        }) + number.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');

    /// <summary>Lỗi đầu tiên của cấu hình, hoặc null khi dùng được. Mẫu phải được chuẩn hoá trước.</summary>
    public static NumberingIssue? Validate(string template, int digits, long start, long step, long? warning,
        NumberingReset reset, bool perDistributor)
    {
        if (template.Length > MaxTemplateLength)
            return new(NumberingErrorCodes.TemplateLength, "Max", MaxTemplateLength);

        var longest = template.Length;
        foreach (Match match in Tokens().Matches(template))
        {
            var width = match.Value switch
            {
                Year => 4,
                ShortYear or Month or Day => 2,
                Distributor => MaxDistributorLength,
                _ => -1
            };
            if (width < 0)
                return new(NumberingErrorCodes.TemplateToken, "Token", match.Value);
            longest += width - match.Length;
        }

        foreach (var character in Tokens().Replace(template, ""))
            if (!char.IsAsciiLetterOrDigit(character) && character is not ('-' or '/'))
                return new(NumberingErrorCodes.TemplateCharacter, "Character", character == ' ' ? "␠" : character.ToString());

        if (digits is < MinDigits or > MaxDigits)
            return new(NumberingErrorCodes.Digits);
        var max = MaxNumber(digits);
        if (start < 1 || start > max || step < 1 || step > max)
            return new(NumberingErrorCodes.Range, "Max", max);
        if (warning is { } value && (value < 1 || value > max))
            return new(NumberingErrorCodes.WarningRange, "Max", max);

        var year = template.Contains(Year, StringComparison.Ordinal) || template.Contains(ShortYear, StringComparison.Ordinal);
        var month = template.Contains(Month, StringComparison.Ordinal);
        var day = template.Contains(Day, StringComparison.Ordinal);
        if (reset == NumberingReset.Year && !year)
            return new(NumberingErrorCodes.YearRequired);
        if (reset == NumberingReset.Month && !(year && month))
            return new(NumberingErrorCodes.MonthRequired);
        if (reset == NumberingReset.Day && !(year && month && day))
            return new(NumberingErrorCodes.DayRequired);
        if (perDistributor && !template.Contains(Distributor, StringComparison.Ordinal))
            return new(NumberingErrorCodes.DistributorRequired);
        return longest + digits > MaxNumberLength ? new(NumberingErrorCodes.TooLong, "Max", MaxNumberLength) : null;
    }
}
