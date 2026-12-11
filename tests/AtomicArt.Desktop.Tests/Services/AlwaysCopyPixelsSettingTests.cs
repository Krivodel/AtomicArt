using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.Tests.Services;

public sealed class AlwaysCopyPixelsSettingTests
{
    [Theory]
    [InlineData("false", false, 0)]
    [InlineData("true", true, 1)]
    [InlineData("invalid", false, 0)]
    public void Apply_WithSettingValue_UpdatesTheHostOverrideOnlyWhenTheValueChanges(
        string value, bool expected, int expectedNotifications)
    {
        AlwaysCopyPixelsSetting setting = new(new BooleanSettingValueConverter());
        int notifications = 0;
        setting.ValueChanged += (_, _) => notifications++;

        setting.Apply(value);

        setting.AlwaysCopyPixels.Should().Be(expected);
        setting.CurrentValue.Should().Be(expected);
        notifications.Should().Be(expectedNotifications);
    }
}
