using System.Globalization;

namespace AbpDemo.Promotions;

/// <summary>Cách viết số trên màn hình đơn hàng và thử tính.</summary>
public static class PromotionDisplay
{
    /// <summary>Chỉ hiện phần lẻ khi có: 1.680.000 chứ không phải 1.680.000,00. Đơn vị tiền do lời dịch thêm.</summary>
    public static string Amount(decimal value, CultureInfo culture) => value.ToString("#,0.##", culture);

    /// <summary>
    /// Bỏ số 0 thừa mà cột numeric trong cơ sở dữ liệu mang theo (10.0000 thành 10), vì ô nhập số hiện nguyên
    /// các chữ số của giá trị.
    /// </summary>
    public static decimal Trim(decimal value) => decimal.Parse(
        value.ToString("0.############################", CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
}
