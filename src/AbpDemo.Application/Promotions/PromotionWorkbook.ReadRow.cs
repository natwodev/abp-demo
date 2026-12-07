using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace AbpDemo.Promotions;

internal sealed partial class PromotionWorkbook
{
    internal sealed class ReadRow(Layout layout, IXLRow row)
    {
        public Layout Layout => layout;
        public int Index => row.RowNumber();

        private IXLCell Cell(string field)
        {
            var cell = row.Cell(Array.IndexOf(layout.Fields, field) + 1);
            return cell.HasFormula || cell.DataType == XLDataType.Error
                ? throw new WorkbookCellError(field, "Literal") : cell;
        }

        public string? RawText(string field)
        {
            var cell = Cell(field);
            return cell.DataType switch
            {
                XLDataType.Blank => null,
                XLDataType.Number => cell.GetDouble().ToString("0.############################", CultureInfo.InvariantCulture),
                XLDataType.Text => cell.GetText(),
                _ => throw new WorkbookCellError(field, "Literal")
            };
        }

        public string? Text(string field)
        {
            var value = RawText(field)?.Trim();
            return string.IsNullOrEmpty(value) ? null : value;
        }

        public string Required(string field) => Text(field) ?? throw new WorkbookCellError(field, "Required");

        public bool Bool(string field)
        {
            var cell = Cell(field);
            if (cell.IsEmpty(XLCellsUsedOptions.Contents))
                return false;
            if (cell.DataType == XLDataType.Boolean)
                return cell.GetBoolean();
            return Text(field)?.ToUpperInvariant() switch
            {
                "TRUE" or "1" or "CÓ" => true,
                "FALSE" or "0" or "KHÔNG" => false,
                _ => throw new WorkbookCellError(field, "InvalidOption")
            };
        }

        public T Enum<T>(string field, bool optional = false) where T : struct, System.Enum =>
            OptionalEnum<T>(field) ?? (optional ? default : throw new WorkbookCellError(field, "Required"));

        public T? OptionalEnum<T>(string field) where T : struct, System.Enum
        {
            var text = Text(field);
            if (text is null)
                return null;
            if (char.IsAsciiLetter(text[0]) && System.Enum.TryParse<T>(text, true, out var result)
                && System.Enum.IsDefined(result) && result.ToString().Equals(text, StringComparison.OrdinalIgnoreCase))
                return result;
            throw new WorkbookCellError(field, "InvalidOption");
        }

        public DateOnly? Date(string field)
        {
            var cell = Cell(field);
            if (cell.IsEmpty(XLCellsUsedOptions.Contents))
                return null;
            if (cell.DataType == XLDataType.DateTime)
                return DateOnly.FromDateTime(cell.GetDateTime());
            if (cell.DataType == XLDataType.Text && DateOnly.TryParseExact(cell.GetText().Trim(),
                ["dd/MM/yyyy", "yyyy-MM-dd"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
                return parsed;
            throw new WorkbookCellError(field, "InvalidDate");
        }

        public decimal? Decimal(string field)
        {
            var cell = Cell(field);
            if (cell.IsEmpty(XLCellsUsedOptions.Contents))
                return null;
            if (cell.DataType == XLDataType.Number && Math.Abs(cell.GetDouble()) <= (double)decimal.MaxValue / 2)
                return (decimal)cell.GetDouble();
            return ParseDecimal(Required(field), field);
        }

        public int Integer(string field, int defaultValue = 0)
        {
            var number = Decimal(field);
            if (number is null)
                return defaultValue;
            if (number < int.MinValue || number > int.MaxValue || decimal.Truncate(number.Value) != number)
                throw new WorkbookCellError(field, "InvalidInteger");
            return (int)number.Value;
        }

        public int PositiveInteger(string field)
        {
            var n = Integer(field);
            return n > 0 ? n : throw new WorkbookCellError(field, "InvalidInteger");
        }

        public static decimal ParseDecimal(string value, string field)
        {
            // Commas in text are ambiguous with thousands grouping. Numeric Excel cells carry an unambiguous value.
            if (NumberText().IsMatch(value) && decimal.TryParse(value, NumberStyles.AllowDecimalPoint |
                    NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number))
                return number;
            throw new WorkbookCellError(field, "InvalidNumber");
        }
    }

    [GeneratedRegex(@"^-?[0-9]+(?:\.[0-9]+)?$", RegexOptions.CultureInvariant)]
    private static partial Regex NumberText();

    internal sealed class WorkbookCellError(string field, string key) : Exception
    {
        public string Field { get; } = field;
        public string Key { get; } = key;
    }
}

internal sealed class WorkbookRead
{
    public int ProgramCount { get; set; }
    public bool HasOrphanGiftRows { get; set; }
    public bool HasOrphanTierRows { get; set; }
    public int ErrorCount { get; private set; }
    public List<WorkbookDraft> Drafts { get; } = [];
    public List<PromotionExcelErrorDto> Errors { get; } = [];
    /// <summary>Điều cần người nhập để ý nhưng không chặn việc nhập.</summary>
    public List<PromotionExcelErrorDto> Warnings { get; } = [];

    public void Warn(PromotionExcelErrorDto warning)
    {
        if (Warnings.Count < 100)
            Warnings.Add(warning);
    }

    public void Add(PromotionExcelErrorDto error)
    {
        ErrorCount++;
        if (Errors.Count < 100)
            Errors.Add(error);
    }

    public PromotionExcelResultDto ToResult(int imported = 0) =>
        new(ProgramCount, imported, ErrorCount, Errors) { Warnings = Warnings };
}

internal sealed record WorkbookDraft(int Row, string Key, SavePromotionDto Input)
{
    public bool HasRowErrors { get; set; }
    public Dictionary<int, (int Row, PromotionBreakDto Dto)> Tiers { get; } = new();
    public Dictionary<(int Tier, int Sequence), (int Row, PromotionFreeItemDto Dto)> Gifts { get; } = new();
    public Dictionary<string, (int Row, RuleNode Node)> Rules { get; } = new(StringComparer.Ordinal);
    public Dictionary<string, int> Exclusions { get; } = new(StringComparer.OrdinalIgnoreCase);
}
