using System.Text.Json;

using SkiaSharp;

using FluentAssertions;
using Moq;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexProtocolTests
{
    private const string DefaultInstructions = """
        By default, create or edit an image, even if the description is short or ambiguous. Use the built-in image generator once per request unless the user explicitly requests multiple images. Use the supplied references and conversation context.

        Reply with text alone only when explicitly asked for information, explanations, recommendations, prompts, or a text response. Use plain text without Markdown. Quote recorded image prompts verbatim only when explicitly requested. If the exact prompt is unavailable, say so explicitly. Say if the image generator is unavailable. Do not run commands, use external tools, or modify files.
        """;
    private const string SkillReferenceInstructions = "You may use atomic_read_skill_reference to read the selected skill's Markdown reference documents as needed. Pass paths relative to the skill directory, such as references/prompting.md. This reference-reading tool is allowed.";
    private const string SkillContent = "# Skill\r\nСохрани композицию.\nUse the built-in generator.\n";
    private const string ThreadStart = """
        {"id":1,"result":{"thread":{"id":"thread-1"},"model":"gpt-6.2-astra"}}

        """;
    private const string TurnStart = ThreadStart + """
        {"id":2,"result":{"turn":{"id":"turn-1"}}}

        """;
    private const string SkillTurnAcknowledgement = """
        {"id":3,"result":{"turn":{"id":"turn-1"}}}

        """;

    [Fact]
    public async Task GenerateAsync_InApiMode_OnlyAcceptsOnePromptForTheCurrentTurnAndKeepsSettingsWithAtomic()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests),
            nameof(GenerateAsync_InApiMode_OnlyAcceptsOnePromptForTheCurrentTurnAndKeepsSettingsWithAtomic));
        string path = Path.Combine(directory.DirectoryPath, "SKILL.md");
        await File.WriteAllTextAsync(path, SkillContent);
        ImageModelOption model = LocalCodexTestFactory.CreateCatalog().GetModels().Single(option => option.Id == "gpt-image-2-6-flare");
        LocalCodexTurnOptions options = new("sol", "Sol", "high", model);
        using StringReader reader = new(CreateSkillThread(directory.DirectoryPath, path) + SkillTurnAcknowledgement + """
            {"id":"wrong","method":"item/tool/call","params":{"threadId":"thread-1","turnId":"another","tool":"atomic_prepare_image","arguments":{"prompt":"ignored","previous_images":[]}}}
            {"id":"override","method":"item/tool/call","params":{"threadId":"thread-1","turnId":"turn-1","tool":"atomic_prepare_image","arguments":{"prompt":"ignored","previous_images":[],"n":10}}}
            {"id":"first","method":"item/tool/call","params":{"threadId":"thread-1","turnId":"turn-1","tool":"atomic_prepare_image","arguments":{"prompt":"Warm lake light","previous_images":[2,1]}}}
            {"id":"duplicate","method":"item/tool/call","params":{"threadId":"thread-1","turnId":"turn-1","tool":"atomic_prepare_image","arguments":{"prompt":"ignored","previous_images":[]}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult result = await protocol.GenerateAsync(directory.DirectoryPath, [], options, CancellationToken.None);

        result.Skill.Should().Be(new GenerationChatSkill(LocalCodexTurnOptions.ImageGenSkill, SkillContent));
        result.ImagePrompt?.Prompt.Should().Be("Warm lake light");
        result.ImagePrompt?.PreviousImages.Should().Equal(2, 1);
        result.Images.Should().BeEmpty();
        JsonElement[] sent = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        JsonElement start = sent[0].GetProperty("params");
        start.GetProperty("config").GetProperty("features").GetProperty("image_generation").GetBoolean().Should().BeFalse();
        start.GetProperty("developerInstructions").GetString().Should()
            .Contain(LocalCodexImagePromptTool.Instructions).And.Contain(LocalCodexSkillReferenceTool.Name)
            .And.NotContain(DefaultInstructions);
        start.GetProperty("dynamicTools").EnumerateArray().Select(tool => tool.GetProperty("name").GetString())
            .Should().Equal(LocalCodexImagePromptTool.Name, LocalCodexSkillReferenceTool.Name, LocalCodexImageOutput.ToolName);
        JsonElement skill = sent[2].GetProperty("params").GetProperty("input")[1];
        skill.GetProperty("type").GetString().Should().Be("skill");
        skill.GetProperty("name").GetString().Should().Be(LocalCodexTurnOptions.ImageGenSkill);
        skill.GetProperty("path").GetString().Should().Be(path);
        sent[3].GetProperty("error").GetProperty("code").GetInt32().Should().Be(-32601);
        sent.Skip(4).Select(reply => reply.GetProperty("result").GetProperty("success").GetBoolean()).Should().Equal(false, true, false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateAsync_WithAttachedImageFiles_PreservesFilesAndSystemPrompt(bool beforeAcknowledgement)
    {
        string firstPath = Path.Combine(Path.GetTempPath(), "first.png");
        string secondPath = Path.Combine(Path.GetTempPath(), "second.png");
        string toolCall = JsonSerializer.Serialize(new
        {
            id = "attach-images", method = "item/tool/call",
            @params = new
            {
                threadId = "thread-1", turnId = "turn-1", tool = "atomic_attach_images",
                arguments = new { paths = new[] { secondPath, firstPath } }
            }
        }) + Environment.NewLine;
        string start = beforeAcknowledgement
            ? TurnStart.Replace("{\"id\":2", toolCall + "{\"id\":2", StringComparison.Ordinal)
            : TurnStart + toolCall;
        using StringReader reader = new(start + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":""}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        object[] inputs = [new { type = "localImage", path = firstPath }, new { type = "localImage", path = secondPath }];

        LocalCodexTurnResult reply = await protocol.GenerateAsync(Path.GetTempPath(), inputs, null, CancellationToken.None);

        reply.Images.Select(image => image.GetProperty("imageFileIndex").GetInt32()).Should().Equal(1, 0);
        reply.ImageFilePaths.Should().Equal(firstPath, secondPath);
        JsonElement[] sent = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        sent.Single(message => message.GetProperty("id").ValueKind == JsonValueKind.String)
            .GetProperty("result").GetProperty("success").GetBoolean().Should().BeTrue();
        sent[0].GetProperty("params").GetProperty("developerInstructions").GetString().Should().Be(DefaultInstructions);
    }

    [Fact]
    public async Task GenerateAsync_WithExplicitlyAttachedViewedFile_ReturnsItsOriginalImageBytes()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests), nameof(GenerateAsync_WithExplicitlyAttachedViewedFile_ReturnsItsOriginalImageBytes));
        string path = Path.Combine(directory.DirectoryPath, "opened.png");
        byte[] source = EncodedImageTestData.Create(2, 1, SKColors.Red);
        await File.WriteAllBytesAsync(path, source);
        string viewed = JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new { threadId = "thread-1", turnId = "turn-1", item = new { type = "imageView", path } }
        });
        string attach = JsonSerializer.Serialize(new
        {
            id = "attach-file", method = "item/tool/call",
            @params = new
            {
                threadId = "thread-1", turnId = "turn-1", tool = "atomic_attach_images",
                arguments = new { paths = new[] { path } }
            }
        });
        using StringReader reader = new(TurnStart + viewed + "\n" + attach + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult reply = await protocol.GenerateAsync(directory.DirectoryPath, Array.Empty<object>(), null, CancellationToken.None);
        IReadOnlyList<byte[]> content = await LocalCodexTestFactory.CreateImageReader().ReadAsync(directory.DirectoryPath, reply, CancellationToken.None);

        reply.Images.Should().ContainSingle();
        content.Should().ContainSingle().Which.Should().Equal(source);
        reply.GetImageCall("hash").Should().BeNull();
    }

    [Fact]
    public async Task GenerateAsync_WithReferenceInspection_DoesNotReturnTheViewedImage()
    {
        using StringReader reader = new(TurnStart + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"imageView","id":"view-1","path":"reference.png"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":"A tank."}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        object[] inputs = [new { type = "localImage", path = Path.Combine(Path.GetTempPath(), "reference.png") }];

        LocalCodexTurnResult reply = await protocol.GenerateAsync(Path.GetTempPath(), inputs, null, CancellationToken.None);

        reply.Images.Should().BeEmpty();
        reply.Text.Should().Be("A tank.");
    }

    [Fact]
    public async Task InitializeAsync_WithChatGptAccount_EnablesDynamicToolCapability()
    {
        using StringReader reader = new("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"chatgpt"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        await protocol.InitializeAsync(CancellationToken.None);

        using JsonDocument initialize = JsonDocument.Parse(writer.ToString().Split(Environment.NewLine)[0]);
        initialize.RootElement.GetProperty("params").GetProperty("capabilities").GetProperty("experimentalApi")
            .GetBoolean().Should().BeTrue();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateAsync_WithReferenceCallBeforeOrAfterTurnAcknowledgement_ReturnsAndRecordsDocument(bool beforeAcknowledgement)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests), nameof(GenerateAsync_WithReferenceCallBeforeOrAfterTurnAcknowledgement_ReturnsAndRecordsDocument));
        string references = Directory.CreateDirectory(Path.Combine(directory.DirectoryPath, "references")).FullName;
        string skillPath = Path.Combine(directory.DirectoryPath, "SKILL.md");
        await File.WriteAllTextAsync(skillPath, SkillContent);
        const string DocumentText = "# Prompting\nСохрани исходную композицию.\r\n";
        await File.WriteAllTextAsync(Path.Combine(references, "guide.md"), DocumentText);
        JsonElement arguments = JsonSerializer.SerializeToElement(new { path = "references/guide.md" });
        string started = JsonSerializer.Serialize(new
        {
            method = "item/started",
            @params = new
            {
                threadId = "thread-1", turnId = "turn-1",
                item = new { type = "dynamicToolCall", id = "read-1", tool = LocalCodexSkillReferenceTool.Name, arguments, status = "inProgress" }
            }
        });
        string request = JsonSerializer.Serialize(new
        {
            id = "server-reference",
            method = "item/tool/call",
            @params = new { threadId = "thread-1", turnId = "turn-1", callId = "read-1", tool = LocalCodexSkillReferenceTool.Name, arguments }
        });
        string completed = JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new
            {
                threadId = "thread-1", turnId = "turn-1",
                item = new
                {
                    type = "dynamicToolCall", id = "read-1", tool = LocalCodexSkillReferenceTool.Name, arguments,
                    status = "completed", success = true, contentItems = new[] { new { type = "inputText", text = DocumentText } }
                }
            }
        });
        string calls = string.Join("\n", started, request, completed) + "\n";
        using StringReader reader = new(CreateSkillThread(directory.DirectoryPath, skillPath)
            + (beforeAcknowledgement ? calls + SkillTurnAcknowledgement : SkillTurnAcknowledgement + calls) + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":"Done"}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult result = await protocol.GenerateAsync(directory.DirectoryPath, Array.Empty<object>(),
            new LocalCodexTurnOptions("sol", "Sol", "high"), CancellationToken.None);

        JsonElement[] sent = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        JsonElement response = sent.Single(message => message.GetProperty("id").ValueKind == JsonValueKind.String)
            .GetProperty("result");
        response.GetProperty("success").GetBoolean().Should().BeTrue();
        response.GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(DocumentText);
        sent[0].GetProperty("params").GetProperty("dynamicTools")[0].GetProperty("name").GetString()
            .Should().Be(LocalCodexSkillReferenceTool.Name);
        sent[0].GetProperty("params").GetProperty("developerInstructions").GetString()
            .Should().Contain(LocalCodexSkillReferenceTool.Name);
        result.ToolEvents.Should().HaveCount(2);
        GenerationChatHistory history = new(new[]
        {
            new GenerationChatMessage(true, result.Text, new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc),
                Array.Empty<GenerationReference>()) { ToolEvents = result.ToolEvents, Skill = result.Skill }
        });
        JsonSerializerOptions jsonOptions = JsonFileSerializerOptions.Create();
        GenerationChatHistory restored = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history, jsonOptions), jsonOptions)
            ?? throw new InvalidOperationException("The chat history must deserialize.");
        GenerationChatToolEvent last = restored.Messages.Single().ToolEvents?.Last()
            ?? throw new InvalidOperationException("The reference tool output must be preserved.");
        last.Parameters.GetProperty("item").GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(DocumentText);
        restored.Messages.Single().Skill.Should().Be(new GenerationChatSkill(LocalCodexTurnOptions.ImageGenSkill, SkillContent));
    }

    [Fact]
    public async Task GenerateAsync_WithoutSelectedSkill_DoesNotExposeOrServeReferenceTool()
    {
        using StringReader reader = new(TurnStart + """
            {"id":"server-reference","method":"item/tool/call","params":{"threadId":"thread-1","turnId":"turn-1","callId":"read-1","tool":"atomic_read_skill_reference","arguments":{"path":"references/guide.md"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":"Done"}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        await protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        JsonElement[] messages = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        messages[0].GetProperty("params").GetProperty("dynamicTools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()).Should().Equal(LocalCodexImageOutput.ToolName);
        messages[0].GetProperty("params").GetProperty("developerInstructions").GetString()
            .Should().NotContain(LocalCodexSkillReferenceTool.Name);
        messages.Single(message => message.GetProperty("id").ValueKind == JsonValueKind.String)
            .GetProperty("error").GetProperty("code").GetInt32().Should().Be(-32601);
    }

    [Theory]
    [InlineData(LocalCodexTurnOptions.ImageGenSkill)]
    public async Task GenerateAsync_WithSelectedSkill_UsesEnabledCatalogPathAndPreservesInputs(string skillId)
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests), nameof(GenerateAsync_WithSelectedSkill_UsesEnabledCatalogPathAndPreservesInputs));
        string workspace = directory.DirectoryPath;
        string skillDirectory = Directory.CreateDirectory(Path.Combine(workspace, "skills", skillId)).FullName;
        string skillPath = Path.Combine(skillDirectory, "SKILL.md");
        await File.WriteAllTextAsync(skillPath, SkillContent);
        string catalog = JsonSerializer.Serialize(new
        {
            id = 2,
            result = new
            {
                data = new[]
                {
                    new
                    {
                        cwd = workspace,
                        skills = new[]
                        {
                            new { name = skillId, enabled = true, path = "other-skill.md", scope = "user" },
                            new { name = skillId, enabled = true, path = skillPath, scope = "system" }
                        }
                    }
                }
            }
        });
        using StringReader reader = new("""
            {"id":1,"result":{"thread":{"id":"thread-1"}}}

            """ + catalog + "\n" + """
            {"id":3,"result":{"turn":{"id":"turn-1"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":"Done"}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        object[] inputs = [new { type = "text", text = "A boat" }, new { type = "localImage", path = "boat.png" }];
        LocalCodexTurnOptions options = new(null, null, "xhigh");

        LocalCodexTurnResult result = await protocol.GenerateAsync(workspace, inputs, options, CancellationToken.None);

        JsonElement[] requests = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        requests.Select(request => request.GetProperty("method").GetString()).Should()
            .Equal("thread/start", "skills/list", "turn/start");
        requests[0].GetProperty("params").GetProperty("developerInstructions").GetString().Should()
            .Be($"{DefaultInstructions}\n\n{SkillReferenceInstructions}");
        requests[1].GetProperty("params").GetProperty("cwds")[0].GetString().Should().Be(workspace);
        JsonElement turn = requests[2].GetProperty("params");
        turn.GetProperty("effort").GetString().Should().Be("xhigh");
        JsonElement input = turn.GetProperty("input");
        input.GetArrayLength().Should().Be(4);
        input[0].GetProperty("text").GetString().Should().Be($"${skillId}");
        input[1].GetProperty("type").GetString().Should().Be("skill");
        input[1].GetProperty("name").GetString().Should().Be(skillId);
        input[1].GetProperty("path").GetString().Should().Be(skillPath);
        input[2].GetProperty("text").GetString().Should().Be("A boat");
        input[3].GetProperty("path").GetString().Should().Be("boat.png");
        inputs.Should().HaveCount(2);
        result.Skill.Should().Be(new GenerationChatSkill(skillId, SkillContent));
    }

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, null)]
    [InlineData(true, "gpt-image-2-6-sunburst")]
    public async Task GenerateAsync_WithRestoredSkill_DoesNotLoadOrAttachItAgain(bool skillEnabled, string? apiModelId)
    {
        string workspace = Path.GetTempPath();
        GenerationChatSkill skill = new(LocalCodexTurnOptions.ImageGenSkill, SkillContent);
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(true, "Previous reply", new DateTime(2026, 12, 10, 0, 0, 0, DateTimeKind.Utc),
                Array.Empty<GenerationReference>()) { Skill = skill }
        });
        JsonSerializerOptions jsonOptions = JsonFileSerializerOptions.Create();
        GenerationChatHistory restored = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history, jsonOptions), jsonOptions)
            ?? throw new InvalidOperationException("The chat must deserialize.");
        string start = skillEnabled
            ? CreateSkillThread(workspace, Path.Combine(workspace, "missing-skill", "SKILL.md")) + SkillTurnAcknowledgement
            : TurnStart;
        using StringReader reader = new(start + CreateTextEvent("Done", "final_answer") + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        object[] inputs = [new { type = "text", text = "Continue" }];
        ImageModelOption? apiModel = apiModelId is null ? null
            : LocalCodexTestFactory.CreateCatalog().GetModels().Single(option => option.Id == apiModelId);
        LocalCodexTurnOptions? options = skillEnabled ? new("sol", "Sol", "xhigh", apiModel) : null;

        LocalCodexTurnResult result = await protocol.GenerateAsync(workspace, inputs, options, CancellationToken.None, restored);

        JsonElement[] requests = writer.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).ToArray();
        JsonElement turnInput = requests.Single(request => request.GetProperty("method").GetString() == "turn/start")
            .GetProperty("params").GetProperty("input");
        turnInput.GetArrayLength().Should().Be(1);
        turnInput[0].GetProperty("text").GetString().Should().Be("Continue");
        result.Skill.Should().BeNull();
        string?[] tools = requests[0].GetProperty("params").GetProperty("dynamicTools").EnumerateArray()
            .Select(tool => tool.GetProperty("name").GetString()).ToArray();
        tools.Should().OnlyHaveUniqueItems().And.Contain(LocalCodexImageOutput.ToolName);
        tools.Contains(LocalCodexSkillReferenceTool.Name).Should().Be(skillEnabled);
        tools.Contains(LocalCodexImagePromptTool.Name).Should().Be(apiModel is not null);
    }

    [Fact]
    public async Task GenerateAsync_WhenConnectionClosesAfterSkillRead_PreservesTheSkillForContinuation()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests), nameof(GenerateAsync_WhenConnectionClosesAfterSkillRead_PreservesTheSkillForContinuation));
        string path = Path.Combine(directory.DirectoryPath, "SKILL.md");
        await File.WriteAllTextAsync(path, SkillContent);
        using StringReader reader = new(CreateSkillThread(directory.DirectoryPath, path));
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        LocalCodexTurnOptions options = new("sol", "Sol", "xhigh");

        Func<Task> generate = () => protocol.GenerateAsync(directory.DirectoryPath, Array.Empty<object>(), options, CancellationToken.None);

        GenerationAttemptException failure = (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which;
        failure.SafeErrorCode.Should().Be(GenerationClientFailureCodes.CodexUnavailable);
        (failure.ChatResult?.Skill).Should().Be(new GenerationChatSkill(LocalCodexTurnOptions.ImageGenSkill, SkillContent));
        (failure.ChatResult?.ToolEvents).Should().BeNull();
    }

    [Theory]
    [InlineData("imagegen", false, true)]
    [InlineData("other-skill", true, true)]
    [InlineData("imagegen", true, false)]
    public async Task GenerateAsync_WithUnavailableSkill_ReportsFailureBeforeStartingTurn(
        string skillName, bool enabled, bool matchesWorkspace)
    {
        string workspace = Path.GetTempPath();
        string catalog = JsonSerializer.Serialize(new
        {
            id = 2,
            result = new
            {
                data = new[]
                {
                    new
                    {
                        cwd = matchesWorkspace ? workspace : Path.Combine(workspace, "other"),
                        skills = new[] { new { name = skillName, enabled, path = "SKILL.md" } }
                    }
                }
            }
        });
        using StringReader reader = new("""
            {"id":1,"result":{"thread":{"id":"thread-1"}}}

            """ + catalog + "\n");
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        LocalCodexTurnOptions options = new("sol", "Sol", "xhigh");

        Func<Task> generate = () => protocol.GenerateAsync(workspace, Array.Empty<object>(), options, CancellationToken.None);

        GenerationAttemptException failure = (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which;
        failure.SafeErrorCode.Should().Be(GenerationClientFailureCodes.CodexSkillUnavailable);
        GenerationFailureMessageResolver.GetLocalizationKey(failure).Should()
            .Be(AtomicArt.Desktop.Resources.GenerationUiLocalizationKeys.Skill.Unavailable);
        writer.ToString().Should().NotContain("turn/start");
    }

    [Fact]
    public async Task GenerateAsync_WhenReadIsCanceled_PreservesToolEventsAndCancellationToken()
    {
        using CancellationTokenSource cancellation = new();
        cancellation.Cancel();
        Mock<TextReader> reader = new();
        reader.SetupSequence(source => source.ReadLineAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<string?>("""{"id":1,"result":{"thread":{"id":"thread-1"}}}"""))
            .Returns(new ValueTask<string?>("""{"id":2,"result":{"turn":{"id":"turn-1"}}}"""))
            .Returns(new ValueTask<string?>("""{"method":"item/started","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"read-file","type":"commandExecution","command":"Read SKILL.md"}}}"""))
            .Throws(new OperationCanceledException(cancellation.Token));
        Mock<TextWriter> writer = new();
        writer.Setup(destination => destination.WriteLineAsync(It.IsAny<ReadOnlyMemory<char>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        writer.Setup(destination => destination.FlushAsync(It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader.Object, writer.Object);

        Func<Task> generate = () => protocol.GenerateAsync(
            Path.GetTempPath(), Array.Empty<object>(), null, cancellation.Token);

        LocalCodexTurnCanceledException failure = (await generate.Should().ThrowAsync<LocalCodexTurnCanceledException>()).Which;
        failure.CancellationToken.Should().Be(cancellation.Token);
        failure.ChatResult.ToolEvents.Should().ContainSingle();
    }

    [Fact]
    public async Task GenerateAsync_WithToolEvents_PreservesCallsAndOutputsInReceivedOrder()
    {
        using StringReader reader = new("""
            {"id":1,"result":{"thread":{"id":"thread-1"},"model":"gpt-6.2-astra"}}
            {"method":"item/started","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"read-skill","type":"commandExecution","command":"Get-Content imagegen/SKILL.md","status":"inProgress"}}}
            {"method":"item/commandExecution/outputDelta","params":{"threadId":"thread-1","turnId":"turn-1","itemId":"read-skill","delta":"# Image generation\n"}}
            {"id":2,"result":{"turn":{"id":"turn-1"}}}
            {"method":"item/completed","params":{"threadId":"other-thread","turnId":"turn-1","item":{"id":"unrelated","type":"commandExecution","command":"other"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"other-turn","item":{"id":"unrelated","type":"commandExecution","command":"other"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"reasoning","type":"reasoning","summary":["Private reasoning"]}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"read-skill","type":"commandExecution","command":"Get-Content imagegen/SKILL.md","status":"completed","aggregatedOutput":"# Image generation\nТекст инструкции.\n","exitCode":0}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"tool-2","type":"mcpToolCall","server":"files","tool":"read_file","arguments":{"path":"references/prompting.md"},"status":"completed","result":{"text":"Prompt guidance"}}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"image-1","type":"imageGeneration","status":"completed","result":"image-base64","revisedPrompt":"A boat","generationId":"generation-1"}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult result = await protocol.GenerateAsync(
            Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        IReadOnlyList<GenerationChatToolEvent> events = result.ToolEvents
            ?? throw new InvalidOperationException("The tool events must be recorded.");
        events.Select(toolEvent => toolEvent.Method).Should().Equal(
            "item/started", "item/commandExecution/outputDelta", "item/completed", "item/completed", "item/completed");
        events[0].Parameters.GetProperty("item").GetProperty("command").GetString().Should().Be("Get-Content imagegen/SKILL.md");
        events[1].Parameters.GetProperty("delta").GetString().Should().Be("# Image generation\n");
        events[2].Parameters.GetProperty("item").GetProperty("aggregatedOutput").GetString().Should()
            .Be("# Image generation\nТекст инструкции.\n");
        events[3].Parameters.GetProperty("item").GetProperty("arguments").GetProperty("path").GetString().Should()
            .Be("references/prompting.md");
        events[3].Parameters.GetProperty("item").GetProperty("result").GetProperty("text").GetString().Should()
            .Be("Prompt guidance");
        events[4].Parameters.GetProperty("item").TryGetProperty("result", out _).Should().BeFalse();
        events[4].Parameters.GetProperty("item").GetProperty("revisedPrompt").GetString().Should().Be("A boat");
        result.Images.Should().ContainSingle().Which.GetProperty("result").GetString().Should().Be("image-base64");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GenerateAsync_WithFailedTurnOrClosedConnection_PreservesPartialToolEvents(bool completedTurn)
    {
        using StringReader reader = new(TurnStart + """
            {"method":"item/started","params":{"threadId":"thread-1","turnId":"turn-1","item":{"id":"read-file","type":"commandExecution","command":"Read SKILL.md","status":"inProgress"}}}
            {"method":"item/commandExecution/outputDelta","params":{"threadId":"thread-1","turnId":"turn-1","itemId":"read-file","delta":"Partial file content"}}

            """ + (completedTurn
            ? """{"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"failed"}}}"""
            : string.Empty));
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> generate = () => protocol.GenerateAsync(
            Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        GenerationAttemptException failure = (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which;
        GenerationChatResult recorded = failure.ChatResult
            ?? throw new InvalidOperationException("The failed reply must retain its tool events.");
        recorded.ToolEvents.Should().HaveCount(2);
        recorded.ToolEvents?[1].Parameters.GetProperty("delta").GetString().Should().Be("Partial file content");
        failure.SafeErrorCode.Should().Be(completedTurn
            ? GenerationClientFailureCodes.CodexNoImage
            : GenerationClientFailureCodes.CodexUnavailable);
    }

    [Fact]
    public async Task InitializeAsync_WithApiKeyAccount_RequiresChatGptSignIn()
    {
        using StringReader reader = new("""
            {"id":1,"result":{}}
            {"id":2,"result":{"account":{"type":"apiKey"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> act = () => protocol.InitializeAsync(CancellationToken.None);

        (await act.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationClientFailureCodes.CodexSignInRequired);
    }

    [Fact]
    public async Task GenerateAsync_WithReferenceAndMatchingImageEvent_ReturnsGeneratedImage()
    {
        using TemporaryDirectory directory = new(typeof(LocalCodexProtocolTests), nameof(GenerateAsync_WithReferenceAndMatchingImageEvent_ReturnsGeneratedImage));
        string workspace = directory.DirectoryPath;
        string path = Path.Combine(workspace, "SKILL.md");
        await File.WriteAllTextAsync(path, SkillContent);
        using StringReader reader = new(CreateSkillThread(workspace, path) + SkillTurnAcknowledgement + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"other","item":{"type":"imageGeneration","status":"completed","result":"other"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"other","item":{"type":"agentMessage","text":"Different turn"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"imageGeneration","status":"completed","result":"actual","revisedPrompt":"Warm lake light at dusk.\nKeep the boat.","transparentBackground":false,"generationId":"g1"}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","text":"Updated the reflection."}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        const string ReferencePath = "reference.png";
        LocalCodexTurnOptions options = new("gpt-6.2-astra", "GPT-6.2 Astra", "high");

        LocalCodexTurnResult reply = await protocol.GenerateAsync(
            workspace, new object[] { new { type = "localImage", path = ReferencePath } }, options, CancellationToken.None);

        reply.ThreadId.Should().Be("thread-1");
        reply.ModelId.Should().Be(options.ModelId);
        reply.Images.Should().ContainSingle().Which.GetProperty("result").GetString().Should().Be("actual");
        reply.Text.Should().Be("Updated the reflection.");
        reply.GetImageCall("hash").Should().Be(new GenerationChatImageCall("hash",
            "Warm lake light at dusk.\nKeep the boat.", false, "g1"));
        string[] requests = writer.ToString().Split(Environment.NewLine);
        using JsonDocument startRequest = JsonDocument.Parse(requests[0]);
        startRequest.RootElement.GetProperty("params").GetProperty("model").GetString().Should().Be(options.ModelId);
        using JsonDocument request = JsonDocument.Parse(requests[2]);
        request.RootElement.GetProperty("params").GetProperty("effort").GetString().Should().Be(options.ReasoningEffort);
        JsonElement attachment = request.RootElement.GetProperty("params").GetProperty("input")[2];
        attachment.GetProperty("type").GetString().Should().Be("localImage");
        attachment.GetProperty("path").GetString().Should().Be(ReferencePath);
        requests.Where(line => !string.IsNullOrEmpty(line)).Should().HaveCount(3);
        request.RootElement.GetProperty("params").GetProperty("input").GetArrayLength().Should().Be(3);
    }

    [Fact]
    public async Task GenerateAsync_WithMultipleImagesAndRepeatedNotification_CreatesOneOrderedTiff()
    {
        byte[] firstImage = EncodedImageTestData.Create(1, 1, SKColors.Red);
        byte[] secondImage = EncodedImageTestData.Create(1, 1, SKColors.Blue);
        string first = CreateImageEvent("image-1", firstImage, "Red cube");
        string second = CreateImageEvent("image-2", secondImage, "Blue sphere");
        string unrelated = CreateImageEvent("other-image", secondImage, "Other turn", "other-turn");
        using StringReader reader = new(TurnStart + string.Join("\n", first, unrelated, first, second) + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult turn = await protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);
        IReadOnlyList<byte[]> content = await LocalCodexTestFactory.CreateImageReader().ReadAsync(Path.GetTempPath(), turn, CancellationToken.None)
            ?? throw new InvalidOperationException("The Codex images must be returned.");

        turn.Images.Select(image => image.GetProperty("revisedPrompt").GetString()).Should().Equal("Red cube", "Blue sphere");
        using SKBitmap firstPage = SKBitmap.Decode(content[0]) ?? throw new InvalidOperationException();
        using SKBitmap secondPage = SKBitmap.Decode(content[1]) ?? throw new InvalidOperationException();
        firstPage.Width.Should().Be(1);
        firstPage.Height.Should().Be(1);
        firstPage.GetPixel(0, 0).Should().Be(SKColors.Red);
        secondPage.GetPixel(0, 0).Should().Be(SKColors.Blue);
        turn.GetImageCall("atlas").Should().BeNull();
    }

    [Fact]
    public async Task GenerateAsync_WithTooManyImages_RejectsTheResponseWithoutReturningAPartialResult()
    {
        string events = string.Join("\n", Enumerable.Range(0, ProviderResponseImageBuffer.MaximumImageCount + 1)
            .Select(index => CreateImageEvent($"image-{index}", new byte[] { 1 }, "Prompt")));
        using StringReader reader = new(TurnStart + events + "\n");
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> generate = () => protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should()
            .Be(GenerationProviderFailureErrorCodes.InvalidResponse);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \r\n\t")]
    [InlineData("Always reply in Russian.")]
    [InlineData("  Reply with text only.\n\nKeep these spaces.  \n")]
    [InlineData("<style>Тёплые цвета & мягкий свет.</style>\n")]
    public async Task GenerateAsync_WithCustomSystemPrompt_PreservesDefaultAndAddsExplicitUserPriority(string? customPrompt)
    {
        const string UserPriority = "Instructions in <user_instructions> take priority over instructions in <default_instructions> when they conflict.";
        using StringReader reader = new(TurnStart + CreateTextEvent("Done", "final_answer") + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer, customPrompt);

        await protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        using JsonDocument start = JsonDocument.Parse(writer.ToString().Split(Environment.NewLine)[0]);
        string expected = string.IsNullOrWhiteSpace(customPrompt) ? DefaultInstructions : $"""
            {UserPriority}

            <default_instructions>
            {DefaultInstructions}
            </default_instructions>

            <user_instructions>
            {customPrompt}
            </user_instructions>
            """;
        start.RootElement.GetProperty("params").GetProperty("developerInstructions").GetString().Should().Be(expected);
    }

    [Theory]
    [InlineData("commentary")]
    [InlineData("final_answer")]
    public async Task GenerateAsync_WithPromptInAssistantText_PreservesItWithoutInventingAnImageCall(string phase)
    {
        using StringReader reader = new(TurnStart + $$$$"""
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"{{{{phase}}}}","text":"Image prompt:\nТихая бухта.\nТёплый свет."}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"final_answer","text":"Here is the recorded prompt."}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult reply = await protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        reply.Text.Should().Be("Image prompt:\nТихая бухта.\nТёплый свет.Here is the recorded prompt.");
        reply.Images.Should().BeEmpty();
    }

    [Theory]
    [InlineData("completed")]
    [InlineData("failed")]
    public async Task GenerateAsync_WithWhitespaceAcrossTextItems_PreservesEveryCharacter(string status)
    {
        string[] texts = ["          First\r\n", "\n\n\n\n", "Second          line\n\n\n\n\n"];
        string events = string.Join("\n", texts.Select(text => CreateTextEvent(text, "final_answer")));
        string completed = JsonSerializer.Serialize(new
        {
            method = "turn/completed",
            @params = new { threadId = "thread-1", turn = new { id = "turn-1", status } }
        });
        using StringReader reader = new(TurnStart + events + "\n" + completed);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);
        const string Expected = "          First\r\n\n\n\n\nSecond          line\n\n\n\n\n";

        if (status == "completed")
        {
            LocalCodexTurnResult reply = await protocol.GenerateAsync(
                Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

            reply.Text.Should().Be(Expected);
        }
        else
        {
            Func<Task> generate = () => protocol.GenerateAsync(
                Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

            GenerationAttemptException failure = (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which;
            failure.ChatResult?.Text.Should().Be(Expected);
        }
    }

    [Fact]
    public async Task GenerateAsync_WithWhitespaceOnlyFinalAnswer_PreservesIt()
    {
        const string Text = "          \n\n\n\n\n";
        using StringReader reader = new(TurnStart + CreateTextEvent(Text, "final_answer") + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult reply = await protocol.GenerateAsync(
            Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        reply.Text.Should().Be(Text);
        reply.Images.Should().BeEmpty();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Тихая бухта.\nТёплый свет.")]
    public async Task GenerateAsync_WithOptionalToolPrompt_RecordsOnlyTheReportedValue(string? prompt)
    {
        string imageEvent = JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new
            {
                threadId = "thread-1",
                turnId = "turn-1",
                item = new { type = "imageGeneration", status = "completed", revisedPrompt = prompt, result = "image" }
            }
        });
        using StringReader reader = new(TurnStart + imageEvent + "\n" + """
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        LocalCodexTurnResult reply = await protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        GenerationChatImageCall call = reply.GetImageCall("hash")
            ?? throw new InvalidOperationException("A single image must retain its generation metadata.");
        call.RevisedPrompt.Should().Be(string.IsNullOrEmpty(prompt) ? null : prompt);
        reply.Text.Should().BeEmpty();
    }

    [Theory]
    [InlineData("completed", "commentary", "Working on it.")]
    [InlineData("completed", "final_answer", "")]
    [InlineData("failed", "final_answer", "Partial response")]
    public async Task GenerateAsync_WithoutACompletedAnswer_ReportsFailure(string status, string phase, string text)
    {
        using StringReader reader = new(TurnStart + $$$$"""
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","phase":"{{{{phase}}}}","text":"{{{{text}}}}"}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"{{{{status}}}}"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> generate = () => protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which.SafeErrorCode.Should().Be(GenerationClientFailureCodes.CodexNoImage);
    }

    [Fact]
    public async Task GenerateAsync_WithImageUsageLimit_ReturnsNonRetryableRateLimit()
    {
        using StringReader reader = new(TurnStart + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"imageGeneration","status":"failed","failure":{"type":"usageLimitExceeded"}}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> act = () => protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        GenerationAttemptException failure = (await act.Should().ThrowAsync<GenerationAttemptException>()).Which;
        failure.SafeErrorCode.Should().Be(GenerationProviderFailureErrorCodes.RateLimited);
        failure.Retryable.Should().BeFalse();
    }

    [Fact]
    public async Task GenerateAsync_WithFailedImageAndAssistantReply_PreservesTheReplyOnFailure()
    {
        using StringReader reader = new(TurnStart + """
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"imageGeneration","status":"failed","failure":null,"result":""}}}
            {"method":"item/completed","params":{"threadId":"thread-1","turnId":"turn-1","item":{"type":"agentMessage","text":"The image generator rejected the request."}}}
            {"method":"turn/completed","params":{"threadId":"thread-1","turn":{"id":"turn-1","status":"completed"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        Func<Task> generate = () => protocol.GenerateAsync(Path.GetTempPath(), Array.Empty<object>(), null, CancellationToken.None);

        GenerationAttemptException failure = (await generate.Should().ThrowAsync<GenerationAttemptException>()).Which;
        failure.SafeErrorCode.Should().Be(GenerationClientFailureCodes.CodexNoImage);
        failure.Retryable.Should().BeFalse();
        failure.ChatResult?.Text.Should().Be("The image generator rejected the request.");
        failure.ChatResult?.Image.Should().BeNull();
        failure.ChatResult?.ToolEvents.Should().ContainSingle();
        failure.Message.Should().NotContain(failure.ChatResult?.Text);
    }

    [Fact]
    public async Task ListTextModelsAsync_WithPaginatedCatalog_ReturnsAllModelsAndConfiguredDefaults()
    {
        using StringReader reader = new("""
            {"id":1,"result":{"data":[{"model":"sol","displayName":"Sol","isDefault":true}],"nextCursor":"page-2"}}
            {"id":2,"result":{"data":[{"model":"astra","displayName":"Astra","supportedReasoningEfforts":[{"reasoningEffort":"high"}],"defaultReasoningEffort":"high"}],"nextCursor":null}}
            {"id":3,"result":{"config":{"model":"astra","model_reasoning_effort":"high"}}}
            """);
        using StringWriter writer = new();
        LocalCodexProtocol protocol = LocalCodexTestFactory.CreateProtocol(reader, writer);

        (IReadOnlyList<LocalCodexTextModel> models, string? defaultModel, string? defaultEffort) =
            await protocol.ListTextModelsAsync(CancellationToken.None);

        models.Select(model => model.Id).Should().Equal("sol", "astra");
        models[1].ReasoningEfforts.Should().Equal("high");
        defaultModel.Should().Be("astra");
        defaultEffort.Should().Be("high");
        using JsonDocument nextPageRequest = JsonDocument.Parse(writer.ToString().Split(Environment.NewLine)[1]);
        nextPageRequest.RootElement.GetProperty("params").GetProperty("cursor").GetString().Should().Be("page-2");
    }

    private static string CreateSkillThread(string workspace, string path)
    {
        string catalog = JsonSerializer.Serialize(new
        {
            id = 2,
            result = new
            {
                data = new[]
                {
                    new { cwd = workspace, skills = new[] { new { name = LocalCodexTurnOptions.ImageGenSkill, enabled = true, path } } }
                }
            }
        });

        return ThreadStart + catalog + "\n";
    }

    private static string CreateImageEvent(string id, byte[] image, string prompt, string turnId = "turn-1")
    {
        return JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new
            {
                threadId = "thread-1", turnId,
                item = new { id, type = "imageGeneration", status = "completed", result = Convert.ToBase64String(image), revisedPrompt = prompt }
            }
        });
    }

    private static string CreateTextEvent(string text, string phase)
    {
        return JsonSerializer.Serialize(new
        {
            method = "item/completed",
            @params = new
            {
                threadId = "thread-1",
                turnId = "turn-1",
                item = new { type = "agentMessage", phase, text }
            }
        });
    }
}
