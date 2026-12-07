using System.Globalization;
using Xunit;

namespace AbpDemo.Promotions;

public class PromotionDisplayTests
{
    [Theory]
    [InlineData("1680000.00", "1.680.000")]
    [InlineData("0.00", "0")]
    [InlineData("1234.50", "1.234,5")]
    [InlineData("99.99", "99,99")]
    public void Amount_shows_decimals_only_when_there_are_some(string value, string shown) =>
        Assert.Equal(shown, PromotionDisplay.Amount(Parse(value), CultureInfo.GetCultureInfo("vi-VN")));

    [Theory]
    [InlineData("10.0000", "10")]
    [InlineData("240000.00", "240000")]
    [InlineData("0.5000", "0.5")]
    [InlineData("0", "0")]
    public void Trim_drops_the_padding_zeros_of_database_numbers(string value, string typed) =>
        Assert.Equal(typed, PromotionDisplay.Trim(Parse(value)).ToString(CultureInfo.InvariantCulture));

    private static decimal Parse(string value) => decimal.Parse(value, CultureInfo.InvariantCulture);
}
