using FluentAssertions;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Settings;

namespace AtomicArt.Desktop.Tests.Services.Settings;

public sealed class ReferenceCompressionFormatsSettingTests
{
    [Fact]
    public void Apply_WithSavedSelection_RestoresItAndKeepsEarlierSnapshotsUnchanged()
    {
        ReferenceCompressionFormatsSetting original = new();
        IReadOnlySet<string> snapshot = original.AllowedContentTypes;
        original.SetAllowedFormats(new string[] { GenerationImageContentTypes.Png, GenerationImageContentTypes.Jpeg });
        ReferenceCompressionFormatsSetting restored = new();

        restored.Apply(original.GetSerializedValue());

        restored.AllowedContentTypes.Should().BeEquivalentTo(GenerationImageContentTypes.Png, GenerationImageContentTypes.Jpeg);
        snapshot.Should().Contain(GenerationImageContentTypes.Webp);
        original.AllowedContentTypes.Should().NotContain(GenerationImageContentTypes.Webp);
    }

    [Fact]
    public void Apply_WithNoFormats_PreservesTheSelectionAfterRestart()
    {
        ReferenceCompressionFormatsSetting setting = new();

        setting.Apply("[]");

        setting.AllowedContentTypes.Should().BeEmpty();
        setting.GetSerializedValue().Should().Be("[]");
    }

    [Theory]
    [InlineData("broken")]
    [InlineData("{}")]
    [InlineData("null")]
    public void Apply_WithInvalidSavedValue_PreservesExistingSelection(string value)
    {
        ReferenceCompressionFormatsSetting setting = new();
        setting.SetAllowedFormats(new string[] { GenerationImageContentTypes.Png });

        setting.Apply(value);

        setting.AllowedContentTypes.Should().Equal(GenerationImageContentTypes.Png);
    }
}
