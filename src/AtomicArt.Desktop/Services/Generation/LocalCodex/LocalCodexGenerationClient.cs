using System.Diagnostics;
using System.Text.Json;

using Microsoft.Extensions.Options;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Resources;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed class LocalCodexGenerationClient(
    LocalCodexSettings settings,
    LocalCodexAppServer appServer,
    IGenerationImageFormatRegistry formatRegistry,
    LocalCodexImageReader imageReader,
    ILocalizationTextProvider textProvider,
    IOptions<GenerationClientOptions> options,
    IGenerationReferenceStore referenceStore,
    IGenerationStreamingResultStore resultStore)
{
    private readonly LocalCodexImageReader _imageReader = imageReader ?? throw new ArgumentNullException(nameof(imageReader));
    private readonly IGenerationReferenceStore _referenceStore =
        referenceStore ?? throw new ArgumentNullException(nameof(referenceStore));

    public async Task<(GenerationBatchDto Batch, GenerationChatResult ChatResult)> CreateGenerationAsync(
        ImageGenerationRequestDto request, Guid generationId, LocalCodexTurnOptions? turnOptions,
        GenerationChatHistory? history,
        Func<ImageGenerationRequestDto, CancellationToken, Task<GenerationBatchDto>> generateImages,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(generateImages);
        turnOptions ??= new LocalCodexTurnOptions(null, null, null);
        ValidateRequest(request, turnOptions.ApiImageModel);

        LocalCodexOptions configuration = settings.Current;

        if (!configuration.Enabled)
        {
            throw new GenerationAttemptException(
                "Local Codex is disabled.", GenerationClientFailureCodes.CodexUnavailable, false);
        }

        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(options.Value.ProviderResponseTimeoutSeconds));
        DirectoryInfo workspace = Directory.CreateTempSubdirectory("AtomicArt-Codex-");
        DateTime startedAtUtc = DateTime.UtcNow;
        Stopwatch stopwatch = Stopwatch.StartNew();
        GenerationChatResult? recordedReply = null;

        try
        {
            using LocalCodexInputPreparation input = new(_referenceStore, formatRegistry, textProvider);
            await input.PrepareAsync(request, history, timeout.Token, turnOptions.ApiImageModel).ConfigureAwait(false);
            (LocalCodexTurnResult turn, IReadOnlyList<EncodedGenerationImage> imageResults, string resultHome) = await appServer.RunAsync(
                configuration,
                workspace.FullName,
                async (protocol, home) =>
                {
                    LocalCodexTurnResult reply = await protocol.GenerateAsync(
                        workspace.FullName, input.Inputs, turnOptions, timeout.Token, history)
                        .ConfigureAwait(false);
                    recordedReply = new GenerationChatResult(reply.Text, null) { ToolEvents = reply.ToolEvents, Skill = reply.Skill };
                    IReadOnlyList<EncodedGenerationImage> imageBytes = await _imageReader
                        .ReadResultAsync(home, reply, formatRegistry, timeout.Token).ConfigureAwait(false);

                    return (reply, imageBytes, home);
                },
                timeout.Token).ConfigureAwait(false);
            GenerationBatchDto? apiBatch = null;
            if (turn.ImagePrompt is { } imagePrompt && turnOptions.ApiImageModel is { } imageModel)
            {
                ImageGenerationRequestDto apiRequest = await input.CreateImageRequestAsync(
                    request, imageModel, imagePrompt, timeout.Token).ConfigureAwait(false);
                timeout.Token.ThrowIfCancellationRequested();
                apiBatch = await generateImages(apiRequest, timeout.Token).ConfigureAwait(false);
            }

            DateTime completedAtUtc = DateTime.UtcNow;
            string displayName = LocalCodexImageModel.FormatDisplayName(turnOptions.ModelId == turn.ModelId
                ? turnOptions.ModelDisplayName : turn.ModelId);
            GenerationItemDto template = new(generationId, request.ModelId, displayName, request.Prompt,
                request.AspectRatio, request.Resolution, startedAtUtc, GenerationItemStatus.Generated, null,
                CompletedAtUtc: completedAtUtc, GenerationDuration: stopwatch.Elapsed);

            List<GenerationItemDto> items = [];
            if (apiBatch is not null)
            {
                if (apiBatch.Items.Count == 0 || apiBatch.Items.Any(item => item.Status != GenerationItemStatus.Generated))
                {
                    throw LocalCodexImageReader.CreateInvalidImageException();
                }

                items.AddRange(apiBatch.Items.Select(image => template with
                {
                    Id = image.Id,
                    ImagePath = image.ImagePath,
                    Price = image.Price,
                    Usage = image.Usage
                }));
            }
            else if (imageResults.Count > 0)
            {
                IReadOnlyList<StoredGenerationImage> saved = await SaveNativeImagesAsync(
                    generationId, imageResults, timeout.Token).ConfigureAwait(false);
                items.AddRange(saved.Select(image => template with
                {
                    Id = image.Id,
                    ImagePath = image.Path,
                    Resolution = FormattableString.Invariant($"{image.Width}x{image.Height}")
                }));
            }

            GenerationChatResult result;
            if (items.Count == 0)
            {
                result = new GenerationChatResult(turn.Text, null) { IsTextReply = true };
                items.Add(template);
            }
            else
            {
                result = await StoreImagesAsync(items, turn, timeout.Token).ConfigureAwait(false);

                foreach (JsonElement image in turn.Images)
                {
                    appServer.DeleteGeneratedImage(resultHome, turn.ThreadId, image);
                }
            }

            result = result with { ToolEvents = turn.ToolEvents, Skill = turn.Skill };

            return (new GenerationBatchDto(generationId, items), result);
        }
        catch (OperationCanceledException ex) when (ct.IsCancellationRequested
            && ex is not LocalCodexTurnCanceledException && recordedReply is { } reply)
        {
            throw new LocalCodexTurnCanceledException(ex, reply);
        }
        catch (OperationCanceledException ex) when (!ct.IsCancellationRequested)
        {
            throw new GenerationAttemptException(
                "Codex image generation timed out.", GenerationProviderFailureErrorCodes.Timeout, false)
            {
                ChatResult = (ex as LocalCodexTurnCanceledException)?.ChatResult ?? recordedReply
            };
        }
        catch (GenerationAttemptException ex) when ((recordedReply is { ToolEvents: not null } or { Skill: not null }) && ex.ChatResult is null)
        {
            throw new GenerationAttemptException(ex.Message, ex.SafeErrorCode, ex.Retryable, ex)
            {
                ChatResult = recordedReply
            };
        }
        finally
        {
            appServer.DeleteWorkspace(workspace);
        }
    }

    internal static string FormatPrompt(ImageGenerationRequestDto request, ILocalizationTextProvider textProvider)
    {
        if (GenerationAspectRatios.IsAuto(request.AspectRatio))
        {
            return request.Prompt;
        }

        string aspectRatioLabel = textProvider.Get(GalleryLocalizationKeys.Metadata.AspectRatio);

        return $"{request.Prompt}\n\n{aspectRatioLabel}: {request.AspectRatio}";
    }

    private static void ValidateRequest(ImageGenerationRequestDto request, ImageModelOption? apiImageModel)
    {
        ImageModelOption model = LocalCodexImageModel.Option;

        if (!LocalCodexImageModel.Matches(request.ModelId)
            || string.IsNullOrWhiteSpace(request.Prompt)
            || !(apiImageModel ?? model).AspectRatios.Contains(request.AspectRatio, StringComparer.Ordinal)
            || request.GenerationCount != 1
            || request.AttachedImages.Count > model.MaxAttachedImages
            || request.AttachedImages.Any(image => image.Content.Length > model.MaxAttachedImageBytes
            || !model.SupportedAttachmentContentTypes.Contains(image.ContentType, StringComparer.Ordinal))
            || request.AttachedImages.Sum(image => (long)image.Content.Length) > model.MaxTotalAttachedImageBytes)
        {
            throw new GenerationAttemptException(
                "Invalid local Codex request.", GenerationProtocolErrorCodes.InvalidParameters, false);
        }
    }

    private async Task<IReadOnlyList<StoredGenerationImage>> SaveNativeImagesAsync(
        Guid generationId, IReadOnlyList<EncodedGenerationImage> images, CancellationToken ct)
    {
        List<Stream> sources = images.Select(image => (Stream)new MemoryStream(image.Content, writable: false)).ToList();

        try
        {
            return await GenerationImageResultWriter.SaveAsync(
                resultStore, sources, generationId, generationId, ct).ConfigureAwait(false);
        }
        finally
        {
            foreach (Stream source in sources)
            {
                await source.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    private async Task<GenerationChatResult> StoreImagesAsync(
        IReadOnlyList<GenerationItemDto> items, LocalCodexTurnResult turn, CancellationToken ct)
    {
        Guid storageLeaseId = Guid.NewGuid();
        IEnumerable<string> paths = items.Select(item => string.IsNullOrEmpty(item.ImagePath)
            ? throw LocalCodexImageReader.CreateInvalidImageException()
            : item.ImagePath);

        try
        {
            IReadOnlyList<GenerationReference> references = await GenerationImageReferenceWriter
                .SaveAsync(_referenceStore, storageLeaseId, paths, ct).ConfigureAwait(false);

            GenerationReference first = references.FirstOrDefault() ?? throw LocalCodexImageReader.CreateInvalidImageException();

            return new GenerationChatResult(turn.Text, first, storageLeaseId)
            {
                Images = references,
                ImageGeneration = turn.GetImageCall(first.Hash)
            };
        }
        catch (Exception)
        {
            _referenceStore.Release(storageLeaseId);
            throw;
        }
    }
}
