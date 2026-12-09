using System.Text;
using System.Text.Json;

using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexSkillReferenceToolTests
{
    private const string ThreadId = "thread-1";
    private const string TurnId = "turn-1";
    private const string ReferenceText = "# Prompting\r\nСохрани композицию. 👾\n  Keep these spaces.  \n";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryHandleAsync_WithRelativeOrAbsoluteReference_ReturnsExactText(bool absolutePath)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithRelativeOrAbsoluteReference_ReturnsExactText));
        string file = await CreateReferenceAsync(directory.DirectoryPath, ReferenceText);
        string path = absolutePath ? file : "references/guide.md";

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.SerializeToElement(new { path }));

        response.GetProperty("success").GetBoolean().Should().BeTrue();
        response.GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(ReferenceText);
    }

    [Theory]
    [InlineData("../secret.md")]
    [InlineData("references/../../secret.md")]
    [InlineData("references-other/secret.md")]
    [InlineData("scripts/secret.md")]
    [InlineData("references/secret.json")]
    [InlineData("references/guide.md:secret")]
    public async Task TryHandleAsync_WithPathOutsideAllowedDocuments_ReturnsFailureWithoutFileContent(string path)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithPathOutsideAllowedDocuments_ReturnsFailureWithoutFileContent));
        await CreateReferenceAsync(directory.DirectoryPath, ReferenceText);
        Directory.CreateDirectory(Path.Combine(directory.DirectoryPath, "references-other"));
        Directory.CreateDirectory(Path.Combine(directory.DirectoryPath, "scripts"));
        await File.WriteAllTextAsync(Path.Combine(directory.DirectoryPath, "references-other", "secret.md"), ReferenceText);
        await File.WriteAllTextAsync(Path.Combine(directory.DirectoryPath, "scripts", "secret.md"), ReferenceText);
        await File.WriteAllTextAsync(Path.Combine(directory.DirectoryPath, "references", "secret.json"), ReferenceText);

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.SerializeToElement(new { path }));

        response.GetProperty("success").GetBoolean().Should().BeFalse();
        response.GetRawText().Should().NotContain("Prompting");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TryHandleAsync_WithLinkedFileOrDirectory_RejectsRedirectedReference(bool directoryLink)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithLinkedFileOrDirectory_RejectsRedirectedReference));
        await CreateReferenceAsync(directory.DirectoryPath, ReferenceText);
        string outside = Directory.CreateDirectory(Path.Combine(directory.DirectoryPath, "outside")).FullName;
        string target = Path.Combine(outside, "secret.md");
        await File.WriteAllTextAsync(target, ReferenceText);
        string link = Path.Combine(directory.DirectoryPath, "references", directoryLink ? "linked" : "linked.md");

        if (directoryLink)
        {
            Directory.CreateSymbolicLink(link, outside);
        }
        else
        {
            File.CreateSymbolicLink(link, target);
        }

        string path = directoryLink ? "references/linked/secret.md" : "references/linked.md";

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.SerializeToElement(new { path }));

        response.GetProperty("success").GetBoolean().Should().BeFalse();
        response.GetRawText().Should().NotContain("Prompting");
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"path\":12}")]
    [InlineData("{\"path\":\"\"}")]
    [InlineData("{\"path\":\"references/guide.md\",\"extra\":true}")]
    [InlineData("{\"path\":\"references/\\u0000.md\"}")]
    public async Task TryHandleAsync_WithInvalidArguments_ReturnsSafeFailure(string json)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithInvalidArguments_ReturnsSafeFailure));

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.Deserialize<JsonElement>(json));

        response.GetProperty("success").GetBoolean().Should().BeFalse();
        response.GetRawText().Should().NotContain(directory.DirectoryPath.Replace("\\", "\\\\"));
    }

    [Theory]
    [InlineData("other-thread", TurnId)]
    [InlineData(ThreadId, "other-turn")]
    public async Task TryHandleAsync_WithDifferentThreadOrTurn_DoesNotHandleRequest(string threadId, string turnId)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithDifferentThreadOrTurn_DoesNotHandleRequest));
        JsonElement request = CreateRequest(JsonSerializer.SerializeToElement(new { path = "references/guide.md" }), threadId, turnId);
        LocalCodexSkillReferenceTool tool = LocalCodexTestFactory.CreateReferenceTool();

        JsonElement? response = await tool.TryHandleAsync(request, Path.Combine(directory.DirectoryPath, "SKILL.md"), ThreadId, TurnId, CancellationToken.None);

        response.Should().BeNull();
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(LocalCodexSkillReferenceTool.MaximumDocumentBytes, true)]
    [InlineData(LocalCodexSkillReferenceTool.MaximumDocumentBytes + 1, false)]
    public async Task TryHandleAsync_WithDocumentSize_EnforcesByteLimitWithoutTruncation(int bytes, bool expectedSuccess)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithDocumentSize_EnforcesByteLimitWithoutTruncation));
        await CreateReferenceAsync(directory.DirectoryPath, new string('a', bytes));

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.SerializeToElement(new { path = "references/guide.md" }));

        response.GetProperty("success").GetBoolean().Should().Be(expectedSuccess);

        if (expectedSuccess)
        {
            response.GetProperty("contentItems")[0].GetProperty("text").GetString().Should().HaveLength(bytes);
        }
    }

    [Fact]
    public async Task TryHandleAsync_WithMissingDocument_ReturnsFailure()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithMissingDocument_ReturnsFailure));

        JsonElement response = await ReadAsync(directory.DirectoryPath, JsonSerializer.SerializeToElement(new { path = "references/missing.md" }));

        response.GetProperty("success").GetBoolean().Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n")]
    public async Task ReadSkillAsync_WithMissingOrEmptyDocument_ReportsUnavailableSkill(string? text)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(ReadSkillAsync_WithMissingOrEmptyDocument_ReportsUnavailableSkill));
        string path = Path.Combine(directory.DirectoryPath, "SKILL.md");

        if (text is not null)
        {
            await File.WriteAllTextAsync(path, text);
        }

        LocalCodexSkillReferenceTool tool = LocalCodexTestFactory.CreateReferenceTool();

        Func<Task> read = () => tool.ReadSkillAsync("test-skill", path, CancellationToken.None);

        (await read.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationClientFailureCodes.CodexSkillUnavailable);
    }

    [Fact]
    public async Task TryHandleAsync_WithCanceledRead_PropagatesCancellation()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexSkillReferenceToolTests), nameof(TryHandleAsync_WithCanceledRead_PropagatesCancellation));
        await CreateReferenceAsync(directory.DirectoryPath, ReferenceText);
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        LocalCodexSkillReferenceTool tool = LocalCodexTestFactory.CreateReferenceTool();
        JsonElement request = CreateRequest(JsonSerializer.SerializeToElement(new { path = "references/guide.md" }));

        Func<Task> read = () => tool.TryHandleAsync(request, Path.Combine(directory.DirectoryPath, "SKILL.md"), ThreadId, TurnId, cancellation.Token);

        (await read.Should().ThrowAsync<OperationCanceledException>()).Which.CancellationToken.Should().Be(cancellation.Token);
    }

    private static async Task<string> CreateReferenceAsync(string directory, string text)
    {
        string references = Directory.CreateDirectory(Path.Combine(directory, "references")).FullName;
        string path = Path.Combine(references, "guide.md");
        await File.WriteAllTextAsync(path, text, new UTF8Encoding(false));

        return path;
    }

    private static JsonElement CreateRequest(JsonElement arguments, string threadId = ThreadId, string turnId = TurnId)
    {
        return JsonSerializer.SerializeToElement(new
        {
            id = "server-call",
            method = "item/tool/call",
            @params = new { threadId, turnId, callId = "call-1", tool = LocalCodexSkillReferenceTool.Name, arguments }
        });
    }

    private static async Task<JsonElement> ReadAsync(string directory, JsonElement arguments)
    {
        LocalCodexSkillReferenceTool tool = LocalCodexTestFactory.CreateReferenceTool();

        return await tool.TryHandleAsync(CreateRequest(arguments), Path.Combine(directory, "SKILL.md"), ThreadId, TurnId, CancellationToken.None)
            ?? throw new InvalidOperationException("The reference tool must handle the expected request.");
    }
}
