using System.Globalization;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Converters;

namespace AtomicArt.Desktop.Tests.Converters;

public sealed class FlexibleDecimalTextConverterTests
{
    [Theory]
    [InlineData("ru-RU", "0.8")]
    [InlineData("ru-RU", "0,8")]
    [InlineData("en-US", "0.8")]
    [InlineData("en-US", "0,8")]
    public void Convert_WithEitherDecimalSeparator_ParsesIndependentlyOfCulture(string culture, string text)
    {
        FlexibleDecimalTextConverter converter = new();

        object? value = converter.Convert(text, typeof(decimal?), null, CultureInfo.GetCultureInfo(culture));

        value.Should().Be(0.8m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("0,8.5")]
    public void Convert_WithIncompleteOrInvalidText_ReturnsAnEmptyValue(string text)
    {
        FlexibleDecimalTextConverter converter = new();

        object? value = converter.Convert(text, typeof(decimal?), null, CultureInfo.InvariantCulture);

        value.Should().BeNull();
    }

    [Fact]
    public void ConvertBack_WithAFraction_FormatsWithoutUnnecessaryZeros()
    {
        FlexibleDecimalTextConverter converter = new();

        object text = converter.ConvertBack(0.8m, typeof(string), null, CultureInfo.GetCultureInfo("ru-RU"));

        text.Should().Be("0.8");
    }
}
