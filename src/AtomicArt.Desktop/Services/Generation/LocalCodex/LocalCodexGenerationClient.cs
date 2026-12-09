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
    IAttachedImageCodec imageCodec,
    ILocalizationTextProvider textProvider,
    IOptions<GenerationClientOptions> options,
    IGenerationReferenceStore referenceStore)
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
            (LocalCodexTurnResult turn, byte[]? bytes, string resultHome) = await appServer.RunAsync(
                configuration,
                workspace.FullName,
                async (protocol, home) =>
                {
                    LocalCodexTurnResult reply = await protocol.GenerateAsync(
                        workspace.FullName, input.Inputs, turnOptions, timeout.Token, history)
                        .ConfigureAwait(false);
                    recordedReply = new GenerationChatResult(reply.Text, null) { ToolEvents = reply.ToolEvents, Skill = reply.Skill };
                    byte[]? imageBytes = await _imageReader.ReadAsync(home, reply, timeout.Token).ConfigureAwait(false);

                    return (reply, imageBytes, home);
                },
                timeout.Token).ConfigureAwait(false);
            input.Dispose();

            string? imagePath = null;
            string resolution = request.Resolution;
            GenerationChatResult result;

            if (bytes is not null)
            {
                AttachedImageCodecInfo info = imageCodec.ReadInfo(bytes) ?? throw LocalCodexImageReader.CreateInvalidImageException();
                resolution = FormattableString.Invariant($"{info.Width}x{info.Height}");
                (result, imagePath) = await StoreImageAsync(bytes, turn, timeout.Token).ConfigureAwait(false);
                foreach (JsonElement image in turn.Images)
                {
                    appServer.DeleteGeneratedImage(resultHome, turn.ThreadId, image);
                }
            }
            else
            {
                result = new GenerationChatResult(turn.Text, null) { IsTextReply = true };
            }

            result = result with { ToolEvents = turn.ToolEvents, Skill = turn.Skill };

            GenerationItemDto item = new(
                generationId,
                request.ModelId,
                LocalCodexImageModel.FormatDisplayName(turnOptions?.ModelId == turn.ModelId
                    ? turnOptions?.ModelDisplayName
                    : turn.ModelId),
                request.Prompt,
                request.AspectRatio,
                resolution,
                startedAtUtc,
                GenerationItemStatus.Generated,
                imagePath,
                CompletedAtUtc: DateTime.UtcNow,
                GenerationDuration: stopwatch.Elapsed);

            return (new GenerationBatchDto(generationId, new GenerationItemDto[] { item }), result);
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

    private async Task<(GenerationChatResult Result, string Path)> StoreImageAsync(
        byte[] bytes, LocalCodexTurnResult turn, CancellationToken ct)
    {
        Guid storageLeaseId = Guid.NewGuid();

        try
        {
            AttachedImageDto attachment = new("image.png", GenerationImageContentTypes.Png, bytes);
            IReadOnlyList<GenerationReference> references = await _referenceStore
                .SaveAsync(storageLeaseId, new AttachedImageDto[] { attachment }, ct).ConfigureAwait(false);
            await _referenceStore.PromoteAsync(storageLeaseId, references, ct).ConfigureAwait(false);
            GenerationReference reference = references.Single();
            string path = await _referenceStore.GetExistingFilePathAsync(reference, ct).ConfigureAwait(false)
                ?? throw LocalCodexImageReader.CreateInvalidImageException();
            return (new GenerationChatResult(turn.Text, reference, storageLeaseId)
            {
                ImageGeneration = turn.GetImageCall(reference.Hash)
            }, path);
        }
        catch (Exception)
        {
            _referenceStore.Release(storageLeaseId);
            throw;
        }
    }
}
