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
        GenerationChatHistory? history, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ValidateRequest(request);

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
            await input.PrepareAsync(request, history, timeout.Token).ConfigureAwait(false);
            (LocalCodexTurnResult turn, IReadOnlyList<EncodedGenerationImage> imageResults, string resultHome) = await appServer.RunAsync(
                configuration,
                workspace.FullName,
                async (protocol, home) =>
                {
                    LocalCodexTurnResult reply = await protocol.GenerateAsync(
                        workspace.FullName, input.Inputs, turnOptions, timeout.Token, history)
                        .ConfigureAwait(false);
                    recordedReply = new GenerationChatResult(reply.Text, null) { ToolEvents = reply.ToolEvents, Skill = reply.Skill };
                    IReadOnlyList<EncodedGenerationImage> imageBytes = await _imageReader.ReadResultAsync(home, reply, formatRegistry, timeout.Token).ConfigureAwait(false);

                    return (reply, imageBytes, home);
                },
                timeout.Token).ConfigureAwait(false);
            input.Dispose();

            List<GenerationItemDto> items = [];
            GenerationChatResult result;
            DateTime completedAtUtc = DateTime.UtcNow;
            string displayName = LocalCodexImageModel.FormatDisplayName(turnOptions?.ModelId == turn.ModelId
                ? turnOptions?.ModelDisplayName : turn.ModelId);
            GenerationItemDto template = new(generationId, request.ModelId, displayName, request.Prompt,
                request.AspectRatio, request.Resolution, startedAtUtc, GenerationItemStatus.Generated, null,
                CompletedAtUtc: completedAtUtc, GenerationDuration: stopwatch.Elapsed);

            if (imageResults.Count > 0)
            {
                List<Stream> sources = imageResults.Select(image => (Stream)new MemoryStream(image.Content, writable: false)).ToList();
                IReadOnlyList<StoredGenerationImage> saved;

                try
                {
                    saved = await GenerationImageResultWriter.SaveAsync(resultStore, sources,
                        generationId, generationId, timeout.Token).ConfigureAwait(false);
                }
                finally
                {
                    foreach (Stream source in sources)
                    {
                        await source.DisposeAsync().ConfigureAwait(false);
                    }
                }

                result = await StoreImagesAsync(saved, turn, timeout.Token).ConfigureAwait(false);

                foreach (StoredGenerationImage image in saved)
                {
                    items.Add(template with
                    {
                        Id = image.Id,
                        ImagePath = image.Path,
                        Resolution = FormattableString.Invariant($"{image.Width}x{image.Height}")
                    });
                }

                foreach (JsonElement image in turn.Images)
                {
                    appServer.DeleteGeneratedImage(resultHome, turn.ThreadId, image);
                }
            }
            else
            {
                result = new GenerationChatResult(turn.Text, null) { IsTextReply = true };
                items.Add(template);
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

    private static void ValidateRequest(ImageGenerationRequestDto request)
    {
        ImageModelOption model = LocalCodexImageModel.Option;

        if (!LocalCodexImageModel.Matches(request.ModelId)
            || string.IsNullOrWhiteSpace(request.Prompt)
            || !model.AspectRatios.Contains(request.AspectRatio, StringComparer.Ordinal)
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

    private async Task<GenerationChatResult> StoreImagesAsync(
        IReadOnlyList<StoredGenerationImage> images, LocalCodexTurnResult turn, CancellationToken ct)
    {
        Guid storageLeaseId = Guid.NewGuid();

        try
        {
            IReadOnlyList<GenerationReference> references = await GenerationImageReferenceWriter
                .SaveAsync(_referenceStore, storageLeaseId, images, ct).ConfigureAwait(false);

            GenerationReference first = references[0];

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
