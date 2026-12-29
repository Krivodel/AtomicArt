using System.Text.Json;

using FluentAssertions;
using Moq;
using SkiaSharp;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Desktop.Tests.Services.Gallery.Thumbnails;
using AtomicArt.Desktop.Tests.TestDoubles;
using AtomicArt.Tests.Common;

namespace AtomicArt.Desktop.Tests.Services.Generation.LocalCodex;

public sealed class LocalCodexInputPreparationTests
{
    private static readonly DateTime TimestampUtc = new(2026, 11, 24, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task CreateImageRequestAsync_WithPreviousImage_KeepsCurrentReferenceFirstAndUsesOnlyChosenHistory()
    {
        using TemporaryDirectory files = new(typeof(LocalCodexInputPreparationTests), nameof(CreateImageRequestAsync_WithPreviousImage_KeepsCurrentReferenceFirstAndUsesOnlyChosenHistory));
        GenerationReferenceStore store = GenerationReferenceStoreTests.CreateStore(files.DirectoryPath);
        ImageModelOption model = LocalCodexTestFactory.CreateCatalog().GetModels().Single(option => option.Id == "gpt-image-2-6-flare");
        Guid owner = Guid.Parse("88888888-1111-1111-1111-111111111111");
        AttachedImageDto first = new("one.png", GenerationImageContentTypes.Png, EncodedImageTestData.Create(3, 2, SKColors.Red));
        AttachedImageDto second = new("two.png", GenerationImageContentTypes.Png, EncodedImageTestData.Create(4, 2, SKColors.Blue));
        IReadOnlyList<GenerationReference> saved = await store.SaveAsync(owner, [first, second], CancellationToken.None);
        GenerationChatHistory history = new([new GenerationChatMessage(true, "Result", TimestampUtc, saved)
        {
            Skill = new GenerationChatSkill(LocalCodexTurnOptions.ImageGenSkill, "Instruction from a previous native turn"),
            ToolEvents = [CreateSkillReferenceCall("read-1", "references/prompting.md", true, "Prompting guide")]
        }]);
        ImageGenerationRequestDto request = CreateRequest() with
        {
            AttachedImages = [first],
            Quality = "max",
            Complexity = "low",
            EditLayer = new GenerationEditLayerDto(GenerationEditLayerKind.Mask, first.Content)
        };
        using LocalCodexInputPreparation preparation = new(store,
            GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
        await preparation.PrepareAsync(request, history, CancellationToken.None, model);

        ImageGenerationRequestDto result = await preparation.CreateImageRequestAsync(
            request, model, new LocalCodexImagePrompt("Change the sky", [2]), CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        using JsonDocument skill = JsonDocument.Parse(inputs[0].GetProperty("text").GetString() ?? string.Empty);
        skill.RootElement.GetProperty("skill").GetProperty("content").GetString().Should().Be("Instruction from a previous native turn");
        using JsonDocument reply = JsonDocument.Parse(inputs[1].GetProperty("text").GetString() ?? string.Empty);
        reply.RootElement.GetProperty("toolCalls")[0].GetProperty("contentItems")[0].GetProperty("text").GetString()
            .Should().Be("Prompting guide");
        inputs.ToString().Should().Contain("Previous image 2");
        result.ModelId.Should().Be(model.Id);
        result.Prompt.Should().Be("Change the sky");
        result.Quality.Should().Be(request.Quality);
        result.Complexity.Should().Be(request.Complexity);
        result.EditLayer.Should().BeSameAs(request.EditLayer);
        result.IncludeTemperature.Should().BeFalse();
        result.AttachedImages.Should().HaveCount(2);
        result.AttachedImages[0].Should().BeSameAs(first);
        result.AttachedImages[1].Content.Should().Equal(second.Content);
        Func<Task> nonexistent = () => preparation.CreateImageRequestAsync(
            request, model, new LocalCodexImagePrompt("Change the sky", [3]), CancellationToken.None);
        await nonexistent.Should().ThrowAsync<GenerationAttemptException>();
        store.Release(owner);
    }

    [Fact]
    public async Task PrepareAsync_WithTiffHistory_PassesEachPageAsSeparatePngToCodex()
    {
        using TemporaryDirectory files = new(typeof(LocalCodexInputPreparationTests),
            nameof(PrepareAsync_WithTiffHistory_PassesEachPageAsSeparatePngToCodex));
        GenerationReferenceStore store = GenerationReferenceStoreTests.CreateStore(files.DirectoryPath);
        byte[] content = await TiffTestImages.CreateAsync(
            EncodedImageTestData.Create(3, 2, SKColors.Red), EncodedImageTestData.Create(1, 4, SKColors.Blue));
        Guid owner = Guid.Parse("11111111-1111-1111-1111-111111111111");
        IReadOnlyList<GenerationReference> saved = await store.SaveAsync(owner,
            new[] { new AttachedImageDto("result.tiff", GeneratedImageTiff.ContentType, content) }, CancellationToken.None);
        GenerationChatHistory history = new(new[] { new GenerationChatMessage(true, "Result", TimestampUtc, saved) });
        using LocalCodexInputPreparation preparation = new(store,
            GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(CreateRequest(), history, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        string[] paths = inputs.EnumerateArray().Where(input => input.GetProperty("type").GetString() == "localImage")
            .Select(input => input.GetProperty("path").GetString() ?? string.Empty).ToArray();
        paths.Should().HaveCount(2).And.OnlyContain(path => path.EndsWith(".png", StringComparison.Ordinal));
        using SKBitmap first = SKBitmap.Decode(paths[0]);
        using SKBitmap second = SKBitmap.Decode(paths[1]);
        first.Width.Should().Be(3);
        first.GetPixel(0, 0).Should().Be(SKColors.Red);
        second.Height.Should().Be(4);
        second.GetPixel(0, 0).Should().Be(SKColors.Blue);
        store.Release(owner);
    }

    [Fact]
    public async Task PrepareAsync_WithPersistedAtlas_PreservesEveryOriginalPromptWithoutEmbeddingImageBytes()
    {
        const string FirstPrompt = "Red cube.\r\n  Keep these spaces.  \n";
        const string SecondPrompt = "Синий шар.\nМягкий свет.";
        GenerationReference atlas = new("atlas-hash", "atlas.png", GenerationImageContentTypes.Png);
        GenerationChatToolEvent first = new("item/completed", TimestampUtc, JsonSerializer.SerializeToElement(new
        {
            item = new { id = "image-1", type = "imageGeneration", status = "completed", revisedPrompt = FirstPrompt, generationId = "g1", result = "image-bytes-1" }
        }));
        GenerationChatToolEvent second = new("item/completed", TimestampUtc, JsonSerializer.SerializeToElement(new
        {
            item = new { id = "image-2", type = "imageGeneration", status = "completed", revisedPrompt = SecondPrompt, generationId = "g2", result = "image-bytes-2" }
        }));
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(false, "Two images", TimestampUtc, Array.Empty<GenerationReference>()),
            new GenerationChatMessage(true, "Done", TimestampUtc, new GenerationReference[] { atlas })
            {
                ToolEvents = new GenerationChatToolEvent[] { first, first, second }
            }
        });
        JsonSerializerOptions options = JsonFileSerializerOptions.Create();
        GenerationChatHistory restored = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history, options), options)
            ?? throw new InvalidOperationException("The atlas history must deserialize.");
        Mock<IGenerationReferenceStore> references = CreateReferences();
        references.Setup(store => store.GetExistingFilePathAsync(atlas, It.IsAny<CancellationToken>()))
            .ReturnsAsync(Path.GetFullPath(atlas.FileName));
        using LocalCodexInputPreparation preparation = new(
            references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(CreateRequest(), restored, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        inputs.GetArrayLength().Should().Be(4);
        using JsonDocument reply = JsonDocument.Parse(inputs[1].GetProperty("text").GetString() ?? string.Empty);
        JsonElement calls = reply.RootElement.GetProperty("imageGenerations");
        calls.GetArrayLength().Should().Be(2);
        calls[0].GetProperty("revisedPrompt").GetString().Should().Be(FirstPrompt);
        calls[1].GetProperty("revisedPrompt").GetString().Should().Be(SecondPrompt);
        calls[0].GetProperty("generationId").GetString().Should().Be("g1");
        calls[1].GetProperty("generationId").GetString().Should().Be("g2");
        calls[0].TryGetProperty("result", out _).Should().BeFalse();
        calls[1].TryGetProperty("result", out _).Should().BeFalse();
        reply.RootElement.TryGetProperty("imageGeneration", out _).Should().BeFalse();
    }

    [Fact]
    public async Task PrepareAsync_WithPersistedSkill_PlacesOneExactCopyBeforeTheConversation()
    {
        GenerationChatSkill skill = new("test-skill", "# Skill\r\nСохрани исходный стиль.\n  Keep these spaces.  \n");
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(false, "First request", TimestampUtc, Array.Empty<GenerationReference>()),
            new GenerationChatMessage(true, "First reply", TimestampUtc, Array.Empty<GenerationReference>()) { Skill = skill },
            new GenerationChatMessage(false, "Follow-up", TimestampUtc, Array.Empty<GenerationReference>()),
            new GenerationChatMessage(true, "Second reply", TimestampUtc, Array.Empty<GenerationReference>()) { Skill = skill }
        });
        JsonSerializerOptions options = JsonFileSerializerOptions.Create();
        GenerationChatHistory restored = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history, options), options)
            ?? throw new InvalidOperationException("The chat history must deserialize.");
        using LocalCodexInputPreparation preparation = new(
            CreateReferences().Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(CreateRequest(), restored, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        inputs.GetArrayLength().Should().Be(6);
        using JsonDocument first = JsonDocument.Parse(inputs[0].GetProperty("text").GetString() ?? string.Empty);
        first.RootElement.GetProperty("skill").GetProperty("name").GetString().Should().Be(skill.Id);
        first.RootElement.GetProperty("skill").GetProperty("content").GetString().Should().Be(skill.Content);
        JsonDocument[] messages = inputs.EnumerateArray().Skip(1)
            .Select(input => JsonDocument.Parse(input.GetProperty("text").GetString() ?? string.Empty)).ToArray();

        try
        {
            messages.Select(message => message.RootElement.GetProperty("text").GetString()).Should()
                .Equal("First request", "First reply", "Follow-up", "Second reply", "Continue");
            messages.Any(message => message.RootElement.TryGetProperty("skill", out _)).Should().BeFalse();
        }
        finally
        {
            foreach (JsonDocument message in messages)
            {
                message.Dispose();
            }
        }
    }

    [Fact]
    public async Task PrepareAsync_WithRestoredSkillReferenceReads_PreservesFullResultsInTheirOriginalMessages()
    {
        string firstText = "# Prompting\r\nСохранённый текст: \"свет\", `reference`, <example>.\r\n" + new string('x', 8192);
        const string SecondText = "# Editing\nUse the previously generated image.\n";
        GenerationChatToolEvent firstCall = CreateSkillReferenceCall("read-1", "references/prompting.md", true, firstText);
        GenerationChatToolEvent secondCall = CreateSkillReferenceCall("read-2", "references/sample-prompts.md", true, SecondText);
        GenerationReference image = new("generated-image", "result.png", GenerationImageContentTypes.Png);
        string imagePath = Path.GetFullPath(image.FileName);
        Mock<IGenerationReferenceStore> references = CreateReferences();
        references.Setup(value => value.GetExistingFilePathAsync(image, It.IsAny<CancellationToken>())).ReturnsAsync(imagePath);
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(false, "Создай картинку", TimestampUtc, Array.Empty<GenerationReference>())
            {
                ToolEvents = new GenerationChatToolEvent[] { firstCall }
            },
            new GenerationChatMessage(true, "Готово", TimestampUtc, new GenerationReference[] { image },
                ImageGeneration: new GenerationChatImageCall(image.Hash, "Original image prompt", false, "generation-1"))
            {
                ToolEvents = new GenerationChatToolEvent[] { firstCall with { Method = "item/started" }, firstCall }
            },
            new GenerationChatMessage(false, "Как лучше поправить свет?", TimestampUtc, Array.Empty<GenerationReference>()),
            new GenerationChatMessage(true, "Изменить освещение", TimestampUtc, Array.Empty<GenerationReference>())
            {
                ToolEvents = new GenerationChatToolEvent[] { secondCall }
            }
        });
        JsonSerializerOptions options = JsonFileSerializerOptions.Create();
        GenerationChatHistory restored = JsonSerializer.Deserialize<GenerationChatHistory>(JsonSerializer.Serialize(history, options), options)
            ?? throw new InvalidOperationException("The chat history must deserialize.");
        ImageGenerationRequestDto request = CreateRequest();
        using LocalCodexInputPreparation preparation = new(
            references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(request, restored, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        inputs.GetArrayLength().Should().Be(6);
        using JsonDocument user = JsonDocument.Parse(inputs[0].GetProperty("text").GetString() ?? string.Empty);
        user.RootElement.TryGetProperty("toolCalls", out _).Should().BeFalse();
        using JsonDocument first = JsonDocument.Parse(inputs[1].GetProperty("text").GetString() ?? string.Empty);
        JsonElement firstCalls = first.RootElement.GetProperty("toolCalls");
        firstCalls.GetArrayLength().Should().Be(1);
        firstCalls[0].GetProperty("arguments").GetProperty("path").GetString().Should().Be("references/prompting.md");
        firstCalls[0].GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(firstText);
        first.RootElement.GetProperty("imageGeneration").GetProperty("generationId").GetString().Should().Be("generation-1");
        first.RootElement.GetProperty("imageGeneration").GetProperty("outputImageIndex").GetInt32().Should().Be(0);
        inputs[2].GetProperty("type").GetString().Should().Be("localImage");
        inputs[2].GetProperty("path").GetString().Should().Be(imagePath);
        using JsonDocument second = JsonDocument.Parse(inputs[4].GetProperty("text").GetString() ?? string.Empty);
        JsonElement secondCalls = second.RootElement.GetProperty("toolCalls");
        secondCalls.GetArrayLength().Should().Be(1);
        secondCalls[0].GetProperty("arguments").GetProperty("path").GetString().Should().Be("references/sample-prompts.md");
        secondCalls[0].GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(SecondText);
        using JsonDocument current = JsonDocument.Parse(inputs[5].GetProperty("text").GetString() ?? string.Empty);
        current.RootElement.GetProperty("role").GetString().Should().Be("user");
        current.RootElement.GetProperty("text").GetString().Should().Be(request.Prompt);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PrepareAsync_WithCompletedSkillReferenceCall_PreservesTheRecordedOutcome(bool success)
    {
        string content = success ? "# Stored reference" : "The skill reference document could not be read.";
        GenerationChatToolEvent call = CreateSkillReferenceCall("read-1", "references/prompting.md", success, content);
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(true, "Previous reply", TimestampUtc, Array.Empty<GenerationReference>())
            {
                ToolEvents = new GenerationChatToolEvent[] { call }
            }
        });
        Mock<IGenerationReferenceStore> references = CreateReferences();
        using LocalCodexInputPreparation preparation = new(
            references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(CreateRequest(), history, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        using JsonDocument entry = JsonDocument.Parse(inputs[0].GetProperty("text").GetString() ?? string.Empty);
        JsonElement calls = entry.RootElement.GetProperty("toolCalls");
        calls.GetArrayLength().Should().Be(1);
        calls[0].GetProperty("success").GetBoolean().Should().Be(success);
        calls[0].GetProperty("contentItems")[0].GetProperty("text").GetString().Should().Be(content);
    }

    [Theory]
    [InlineData("item/started", """{"item":{"type":"dynamicToolCall","tool":"atomic_read_skill_reference"}}""")]
    [InlineData("item/completed", """{"item":{"type":"dynamicToolCall","tool":"another_tool"}}""")]
    [InlineData("item/completed", """{"item":{"type":"imageGeneration","result":"Image bytes"}}""")]
    [InlineData("item/completed", """{"item":null}""")]
    [InlineData("item/completed", "{}")]
    [InlineData("item/completed", "null")]
    [InlineData("item/completed", "[]")]
    public async Task PrepareAsync_WithUnfinishedOrUnrelatedToolEvents_OmitsToolCalls(string method, string parameters)
    {
        using JsonDocument data = JsonDocument.Parse(parameters);
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new GenerationChatMessage(true, "Previous reply", TimestampUtc, Array.Empty<GenerationReference>())
            {
                ToolEvents = new GenerationChatToolEvent[] { new GenerationChatToolEvent(method, TimestampUtc, data.RootElement.Clone()) }
            }
        });
        Mock<IGenerationReferenceStore> references = CreateReferences();
        using LocalCodexInputPreparation preparation = new(
            references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

        await preparation.PrepareAsync(CreateRequest(), history, CancellationToken.None);

        JsonElement inputs = JsonSerializer.SerializeToElement(preparation.Inputs);
        using JsonDocument entry = JsonDocument.Parse(inputs[0].GetProperty("text").GetString() ?? string.Empty);
        entry.RootElement.GetProperty("text").GetString().Should().Be("Previous reply");
        entry.RootElement.TryGetProperty("toolCalls", out _).Should().BeFalse();
    }

    [Fact]
    public async Task PrepareAsync_WithRepeatedHistoryAndParallelRequests_ReusesOneFileWithoutReadingImageBytes()
    {
        string root = TestDirectories.GetUniqueDirectoryPath(typeof(LocalCodexInputPreparationTests));

        try
        {
            GenerationReferenceStore store = GenerationReferenceStoreTests.CreateStore(root);
            AttachedImageDto image = new("reference.png", GenerationImageContentTypes.Png,
                GalleryThumbnailTestImages.CreatePngBytes(120, 80));
            Guid originalLease = Guid.NewGuid();
            GenerationReference reference = (await store.SaveAsync(originalLease,
                new AttachedImageDto[] { image }, CancellationToken.None)).Single();
            string path = store.ResolveExistingFilePath(reference) ?? throw new InvalidOperationException("Expected an image.");
            File.SetLastWriteTimeUtc(path, TimestampUtc);
            Mock<IGenerationReferenceStore> references = new(MockBehavior.Strict);
            references.Setup(value => value.RetainReadPathsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<GenerationReference>>(), It.IsAny<CancellationToken>()))
                .Returns((Guid id, IEnumerable<GenerationReference> images, CancellationToken ct) => store.RetainReadPathsAsync(id, images, ct));
            references.Setup(value => value.SaveAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AttachedImageDto>>(), It.IsAny<CancellationToken>()))
                .Returns((Guid id, IReadOnlyList<AttachedImageDto> images, CancellationToken ct) => store.SaveAsync(id, images, ct));
            references.Setup(value => value.GetExistingFilePathAsync(It.IsAny<GenerationReference>(), It.IsAny<CancellationToken>()))
                .Returns((GenerationReference saved, CancellationToken ct) => store.GetExistingFilePathAsync(saved, ct));
            references.Setup(value => value.Release(It.IsAny<Guid>())).Callback<Guid>(store.Release);
            GenerationChatHistory history = new(new GenerationChatMessage[]
            {
                new GenerationChatMessage(false, "Reference", TimestampUtc, new GenerationReference[] { reference }),
                new GenerationChatMessage(true, "Previous result", TimestampUtc, new GenerationReference[] { reference },
                    ImageGeneration: new GenerationChatImageCall(reference.Hash, "Озеро.\nЗакат.", false, "g1"))
                {
                    ToolEvents = new GenerationChatToolEvent[]
                    {
                        new GenerationChatToolEvent("item/completed", TimestampUtc,
                            JsonSerializer.SerializeToElement(new { item = new { type = "commandExecution", aggregatedOutput = "Recorded tool output" } }))
                    }
                }
            });
            ImageGenerationRequestDto request = new(LocalCodexImageModel.Id, "Continue", GenerationAspectRatios.Auto,
                LocalCodexImageModel.Automatic, LocalCodexImageModel.Option.Temperature.Default, 1,
                new AttachedImageDto[] { image });
            using LocalCodexInputPreparation first = new(references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);
            using LocalCodexInputPreparation second = new(references.Object, GenerationImageFormatRegistryTestFactory.Create(), TestLocalizationTextProvider.Default);

            await Task.WhenAll(first.PrepareAsync(request, history, CancellationToken.None),
                second.PrepareAsync(request, history, CancellationToken.None));
            store.Release(originalLease);
            await store.PruneAsync(new HashSet<string>(), CancellationToken.None);
            first.Dispose();
            await store.PruneAsync(new HashSet<string>(), CancellationToken.None);

            File.Exists(path).Should().BeTrue();
            File.GetLastWriteTimeUtc(path).Should().Be(TimestampUtc);
            Directory.GetFiles(GenerationReferenceStoreTests.GetHistoryDirectory(root)).Should().ContainSingle();
            JsonElement inputs = JsonSerializer.SerializeToElement(second.Inputs);
            inputs.GetRawText().Should().NotContain("Recorded tool output").And.NotContain("toolEvents");
            using JsonDocument entry = JsonDocument.Parse(inputs[2].GetProperty("text").GetString() ?? string.Empty);
            JsonElement tool = entry.RootElement.GetProperty("imageGeneration");
            tool.GetProperty("revisedPrompt").GetString().Should().Be("Озеро.\nЗакат.");
            tool.GetProperty("outputImageIndex").GetInt32().Should().Be(0);
            inputs.EnumerateArray().Where(input => input.GetProperty("type").GetString() == "localImage")
                .Should().HaveCount(3).And.OnlyContain(input => input.GetProperty("path").GetString() == path);

            second.Dispose();
            await store.PruneAsync(new HashSet<string>(), CancellationToken.None);

            File.Exists(path).Should().BeFalse();
        }
        finally
        {
            TestDirectories.DeleteIfExists(root);
        }
    }

    private static ImageGenerationRequestDto CreateRequest()
    {
        return new ImageGenerationRequestDto(LocalCodexImageModel.Id, "Continue", GenerationAspectRatios.Auto,
            LocalCodexImageModel.Automatic, LocalCodexImageModel.Option.Temperature.Default, 1, Array.Empty<AttachedImageDto>());
    }

    private static Mock<IGenerationReferenceStore> CreateReferences()
    {
        Mock<IGenerationReferenceStore> references = new(MockBehavior.Strict);
        references.Setup(value => value.RetainReadPathsAsync(It.IsAny<Guid>(), It.IsAny<IEnumerable<GenerationReference>>(), It.IsAny<CancellationToken>()))
            .Returns(Task.CompletedTask);
        references.Setup(value => value.SaveAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyList<AttachedImageDto>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<GenerationReference>());
        references.Setup(value => value.Release(It.IsAny<Guid>()));

        return references;
    }

    private static GenerationChatToolEvent CreateSkillReferenceCall(string id, string path, bool success, string text)
    {
        return new GenerationChatToolEvent("item/completed", TimestampUtc, JsonSerializer.SerializeToElement(new
        {
            item = new
            {
                type = "dynamicToolCall",
                id,
                tool = LocalCodexSkillReferenceTool.Name,
                arguments = new { path },
                status = "completed",
                success,
                contentItems = new[] { new { type = "inputText", text } }
            }
        }));
    }
}
