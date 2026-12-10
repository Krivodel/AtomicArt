using System.Text.Json;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Generation.LocalCodex;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexImageOutputTests
{
    [Theory]
    [InlineData("[]")]
    [InlineData("[0]")]
    [InlineData("[null]")]
    [InlineData("[\"relative.png\"]")]
    [InlineData("[\"\"]")]
    public void TryHandle_WithInvalidSelection_RejectsTheEntireSelection(string paths)
    {
        object[] inputs = [new { type = "localImage", path = Path.Combine(Path.GetTempPath(), "reference.png") }];
        LocalCodexImageOutput output = new(inputs);
        JsonElement request = CreateRequest(JsonSerializer.Deserialize<JsonElement>(paths));

        JsonElement? result = output.TryHandle(request, "thread-1", "turn-1");

        result?.GetProperty("success").GetBoolean().Should().BeFalse();
        output.Images.Should().BeEmpty();
    }

    [Theory]
    [InlineData("other-thread", "turn-1")]
    [InlineData("thread-1", "other-turn")]
    public void TryHandle_WithAnotherTurn_DoesNotServeTheTool(string threadId, string turnId)
    {
        object[] inputs = [new { type = "localImage", path = Path.Combine(Path.GetTempPath(), "reference.png") }];
        LocalCodexImageOutput output = new(inputs);

        JsonElement? result = output.TryHandle(CreateRequest(new[] { Path.Combine(Path.GetTempPath(), "reference.png") }), threadId, turnId);

        result.Should().BeNull();
        output.Images.Should().BeEmpty();
    }

    [Fact]
    public void TryHandle_WithReorderedAndRepeatedInputs_PreservesTheRequestedSequence()
    {
        object[] inputs =
        [
            new { type = "localImage", path = Path.Combine(Path.GetTempPath(), "first.png") },
            new { type = "localImage", path = Path.Combine(Path.GetTempPath(), "second.png") }
        ];
        LocalCodexImageOutput output = new(inputs);

        string first = Path.Combine(Path.GetTempPath(), "first.png");
        string second = Path.Combine(Path.GetTempPath(), "second.png");
        output.TryHandle(CreateRequest(new[] { second, first, second }), "thread-1", "turn-1");

        output.Images.Select(image => image.GetProperty("imageFileIndex").GetInt32()).Should().Equal(1, 0, 1);
    }

    [Fact]
    public void TryHandle_WithViewedImageWithoutInputs_AttachesOnlyTheExplicitlyChosenFile()
    {
        string path = Path.Combine(Path.GetTempPath(), "opened.png");
        LocalCodexImageOutput output = new(Array.Empty<object>());
        output.RecordViewedImage(JsonSerializer.SerializeToElement(new { path }));
        output.Images.Should().BeEmpty();

        JsonElement? result = output.TryHandle(CreateRequest(new[] { path }), "thread-1", "turn-1");

        result?.GetProperty("success").GetBoolean().Should().BeTrue();
        output.ImageFilePaths.Should().Equal(path);
        output.Images.Should().ContainSingle();
    }

    [Fact]
    public void TryHandle_WithGeneratedFile_DoesNotDuplicateAutomaticOutputAndKeepsMetadata()
    {
        string path = Path.Combine(Path.GetTempPath(), "generated.png");
        LocalCodexImageOutput output = new(Array.Empty<object>());
        output.RecordGeneratedImage(JsonSerializer.SerializeToElement(new
        {
            id = "image-1", savedPath = path, generationId = "generation-1", revisedPrompt = "A boat"
        }));

        output.TryHandle(CreateRequest(new[] { path }), "thread-1", "turn-1");

        output.Images.Should().ContainSingle();
        output.Images[0].GetProperty("generationId").GetString().Should().Be("generation-1");
    }

    [Fact]
    public void TryHandle_WithUnknownFile_RejectsAllFilesWithoutDiscardingAutomaticOutput()
    {
        string known = Path.Combine(Path.GetTempPath(), "known.png");
        string unknown = Path.Combine(Path.GetTempPath(), "unknown.png");
        LocalCodexImageOutput output = new(Array.Empty<object>());
        output.RecordGeneratedImage(JsonSerializer.SerializeToElement(new { id = "image-1", savedPath = known }));

        JsonElement? result = output.TryHandle(CreateRequest(new[] { known, unknown }), "thread-1", "turn-1");

        result?.GetProperty("success").GetBoolean().Should().BeFalse();
        output.Images.Should().ContainSingle();
        output.Images[0].GetProperty("savedPath").GetString().Should().Be(known);
    }

    private static JsonElement CreateRequest(object paths)
    {
        return JsonSerializer.SerializeToElement(new
        {
            method = "item/tool/call",
            @params = new
            {
                threadId = "thread-1", turnId = "turn-1", tool = LocalCodexImageOutput.ToolName,
                arguments = new { paths }
            }
        });
    }
}
