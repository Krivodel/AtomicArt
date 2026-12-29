using System.Text.Json;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

internal sealed class LocalCodexInputPreparation : IDisposable
{
    internal IReadOnlyList<object> Inputs => _inputs;

    private static readonly JsonSerializerOptions HistoryOptions = JsonFileSerializerOptions.Create(writeIndented: false);

    private readonly IGenerationReferenceStore _references;
    private readonly IGenerationImageFormatRegistry _formats;
    private readonly ILocalizationTextProvider _text;
    private readonly Guid _leaseId = Guid.NewGuid();
    private readonly List<object> _inputs = [];
    private readonly List<GenerationReference> _historyImages = [];
    private readonly Dictionary<string, string> _files = new(StringComparer.Ordinal);

    internal LocalCodexInputPreparation(
        IGenerationReferenceStore references,
        IGenerationImageFormatRegistry formats,
        ILocalizationTextProvider text)
    {
        _references = references ?? throw new ArgumentNullException(nameof(references));
        _formats = formats ?? throw new ArgumentNullException(nameof(formats));
        _text = text ?? throw new ArgumentNullException(nameof(text));
    }

    public void Dispose()
    {
        _references.Release(_leaseId);
    }

    internal async Task PrepareAsync(
        ImageGenerationRequestDto request, GenerationChatHistory? history, CancellationToken ct,
        ImageModelOption? apiImageModel = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (history is not null)
        {
            if (apiImageModel is null)
            {
                foreach (GenerationChatSkill skill in history.Messages.Select(message => message.Skill)
                    .OfType<GenerationChatSkill>().DistinctBy(skill => skill.Id, StringComparer.Ordinal))
                {
                    _inputs.Add(new
                    {
                        type = "text",
                        text = JsonSerializer.Serialize(new { role = "user", skill = new { name = skill.Id, content = skill.Content } }, HistoryOptions)
                    });
                }
            }

            await _references.RetainReadPathsAsync(_leaseId, history.Messages.SelectMany(message => message.Images), ct)
                .ConfigureAwait(false);

            foreach (GenerationChatMessage message in history.Messages)
            {
                _inputs.Add(new { type = "text", text = SerializeHistoryMessage(message, apiImageModel) });

                foreach (GenerationReference reference in message.Images)
                {
                    await AddImageAsync(reference, ct, apiImageModel is null ? null : _historyImages).ConfigureAwait(false);
                }
            }
        }

        string prompt = LocalCodexGenerationClient.FormatPrompt(request, _text);
        string text = _inputs.Count == 0 ? prompt : JsonSerializer.Serialize(new { role = "user", text = prompt }, HistoryOptions);
        _inputs.Add(new { type = "text", text });

        foreach (AttachedImageDto attachment in request.AttachedImages)
        {
            if (!_formats.TryGetByContentType(attachment.ContentType, out IGenerationImageFormat? format)
                || format is null || !format.MatchesSignature(attachment.Content))
            {
                throw new GenerationAttemptException(
                    "Invalid Codex reference image.", GenerationProtocolErrorCodes.InvalidParameters, false);
            }
        }

        IReadOnlyList<GenerationReference> references = await _references.SaveAsync(_leaseId, request.AttachedImages, ct)
            .ConfigureAwait(false);
        await _references.RetainReadPathsAsync(_leaseId, references, ct).ConfigureAwait(false);

        foreach (GenerationReference reference in references)
        {
            await AddImageAsync(reference, ct).ConfigureAwait(false);
        }
    }

    internal async Task<ImageGenerationRequestDto> CreateImageRequestAsync(
        ImageGenerationRequestDto request, ImageModelOption model, LocalCodexImagePrompt imagePrompt, CancellationToken ct)
    {
        if (!LocalCodexImageModel.IsApiImageSource(model)
            || request.AttachedImages.Count + imagePrompt.PreviousImages.Count > model.MaxAttachedImages)
        {
            throw new GenerationAttemptException(
                "Invalid Codex image model or reference count.", GenerationProtocolErrorCodes.InvalidParameters, false);
        }

        List<AttachedImageDto> attachments = [.. request.AttachedImages];
        foreach (int index in imagePrompt.PreviousImages)
        {
            if (index < 1 || index > _historyImages.Count)
            {
                throw new GenerationAttemptException(
                    "The selected history image is unavailable.", GenerationProtocolErrorCodes.InvalidParameters, false);
            }

            AttachedImageDto attachment = await _references.LoadAsync(_historyImages[index - 1], ct).ConfigureAwait(false)
                ?? throw new GenerationAttemptException(
                    "A Codex conversation image is unavailable.", GenerationProtocolErrorCodes.InvalidParameters, false);
            attachments.Add(attachment);
        }

        return request with
        {
            ModelId = model.Id,
            Prompt = imagePrompt.Prompt,
            AttachedImages = attachments,
            IncludeTemperature = false,
            ThinkingLevel = null
        };
    }

    private static string SerializeHistoryMessage(GenerationChatMessage message, ImageModelOption? apiImageModel)
    {
        Dictionary<string, object?> entry = new(StringComparer.Ordinal)
        {
            ["role"] = message.IsAssistant ? "assistant" : "user",
            ["text"] = message.Text
        };

        if (message.IsAssistant)
        {
            IReadOnlyList<JsonElement> toolCalls = apiImageModel is null ? GetSkillReferenceCalls(message.ToolEvents) : [];

            if (toolCalls.Count > 0)
            {
                entry["toolCalls"] = toolCalls;
            }

            if (message.ImageGeneration is { } call)
            {
                entry["imageGeneration"] = new
                {
                    revisedPrompt = call.RevisedPrompt,
                    transparentBackground = call.TransparentBackground,
                    generationId = call.GenerationId,
                    outputImageIndex = message.Images.Select((image, index) => (image, index))
                        .Where(pair => pair.image.Hash == call.ImageHash).Select(pair => (int?)pair.index).FirstOrDefault()
                };
            }
            else
            {
                IReadOnlyList<JsonElement> imageCalls = GetImageGenerationCalls(message.ToolEvents);

                if (imageCalls.Count > 0)
                {
                    entry["imageGenerations"] = imageCalls;
                }
            }
        }

        return JsonSerializer.Serialize(entry, HistoryOptions);
    }

    private static IReadOnlyList<JsonElement> GetImageGenerationCalls(IReadOnlyList<GenerationChatToolEvent>? events)
    {
        List<JsonElement> calls = [];
        HashSet<string> ids = new(StringComparer.Ordinal);

        foreach (GenerationChatToolEvent toolEvent in events ?? Array.Empty<GenerationChatToolEvent>())
        {
            if (toolEvent.Method == "item/completed"
                && toolEvent.Parameters.ValueKind == JsonValueKind.Object
                && toolEvent.Parameters.TryGetProperty("item", out JsonElement item)
                && item.ValueKind == JsonValueKind.Object
                && LocalCodexProtocol.GetOptionalString(item, "type") == "imageGeneration"
                && LocalCodexProtocol.GetOptionalString(item, "status") == "completed"
                && (LocalCodexProtocol.GetOptionalString(item, "id") is not { } id || ids.Add(id)))
            {
                calls.Add(LocalCodexTurnRecorder.GetImageMetadata(item));
            }
        }

        return calls;
    }

    private static IReadOnlyList<JsonElement> GetSkillReferenceCalls(IReadOnlyList<GenerationChatToolEvent>? events)
    {
        List<JsonElement> calls = [];

        foreach (GenerationChatToolEvent toolEvent in events ?? Array.Empty<GenerationChatToolEvent>())
        {
            if (toolEvent.Method == "item/completed"
                && toolEvent.Parameters.ValueKind == JsonValueKind.Object
                && toolEvent.Parameters.TryGetProperty("item", out JsonElement item)
                && item.ValueKind == JsonValueKind.Object
                && LocalCodexProtocol.GetOptionalString(item, "type") == "dynamicToolCall"
                && LocalCodexProtocol.GetOptionalString(item, "tool") == LocalCodexSkillReferenceTool.Name)
            {
                calls.Add(item);
            }
        }

        return calls;
    }

    private async Task AddImageAsync(GenerationReference reference, CancellationToken ct, List<GenerationReference>? numbered = null)
    {
        if (string.Equals(reference.ContentType, GeneratedImageTiff.ContentType, StringComparison.OrdinalIgnoreCase))
        {
            AttachedImageDto container = await _references.LoadAsync(reference, ct).ConfigureAwait(false)
                ?? throw new GenerationAttemptException("A Codex conversation image is unavailable.",
                    GenerationProtocolErrorCodes.InvalidParameters, false);
            IReadOnlyList<AttachedImageDto> pages = await Task.Run(
                () => GeneratedImageTiff.ExtractPages(container, ct), ct).ConfigureAwait(false);
            IReadOnlyList<GenerationReference> expanded = await _references.SaveAsync(_leaseId, pages, ct).ConfigureAwait(false);
            await _references.RetainReadPathsAsync(_leaseId, expanded, ct).ConfigureAwait(false);

            foreach (GenerationReference page in expanded)
            {
                await AddImageAsync(page, ct, numbered).ConfigureAwait(false);
            }

            return;
        }

        if (!_files.TryGetValue(reference.Hash, out string? path))
        {
            path = await _references.GetExistingFilePathAsync(reference, ct).ConfigureAwait(false)
                ?? throw new GenerationAttemptException(
                    "A Codex conversation image is unavailable.", GenerationProtocolErrorCodes.InvalidParameters, false);
            _files.Add(reference.Hash, path);
        }

        if (numbered is not null)
        {
            numbered.Add(reference);
            _inputs.Add(new { type = "text", text = $"Previous image {numbered.Count}:" });
        }

        _inputs.Add(new { type = "localImage", path });
    }
}
