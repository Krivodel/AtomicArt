using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.Tests.Services.Settings;

public sealed class ToolTipSettingsTests
{
    [Fact]
    public void Defaults_WhenCreated_EnableTooltipsWithEightTenthsOfASecondDelay()
    {
        ToolTipSettings settings = new();

        settings.IsEnabled.Should().BeTrue();
        settings.DelaySeconds.Should().Be(0.8m);
    }

    [Fact]
    public void Apply_AfterSerialization_RestoresBothOptions()
    {
        ToolTipSettings original = new();
        original.SetOptions(false, 1.2m);
        ToolTipSettings restored = new();

        restored.Apply(original.GetSerializedValue());

        restored.IsEnabled.Should().BeFalse();
        restored.DelaySeconds.Should().Be(1.2m);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"DelaySeconds\":-1}")]
    [InlineData("{\"DelaySeconds\":99999999999}")]
    [InlineData("{\"DelaySeconds\":\"three\"}")]
    public void Apply_WithInvalidSavedOptions_KeepsTheCurrentValues(string value)
    {
        ToolTipSettings settings = new();
        settings.SetOptions(false, 1.2m);

        settings.Apply(value);

        settings.IsEnabled.Should().BeFalse();
        settings.DelaySeconds.Should().Be(1.2m);
    }

    [Fact]
    public void SetOptions_WithZeroDelay_AllowsImmediateTooltips()
    {
        ToolTipSettings settings = new();

        settings.SetOptions(true, 0m);

        settings.DelaySeconds.Should().Be(0m);
    }
}
