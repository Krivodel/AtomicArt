using System.Text.Json;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.Services.Generation.LocalCodex;

public sealed class LocalCodexImageReader
{
    private const string InvalidImageMessage = "Codex did not return a valid image.";

    private static readonly string UntrustedImagePath = TrustedPathGuard.CreateFailureMessage(
        "Codex result path", "the current Codex thread's results directory");

    private readonly TrustedFileStreamFactory _streams;

    public LocalCodexImageReader(TrustedFileStreamFactory streams)
    {
        _streams = streams ?? throw new ArgumentNullException(nameof(streams));
    }

    internal static GenerationAttemptException CreateInvalidImageException(Exception? exception = null)
    {
        if (exception is null)
        {
            return new GenerationAttemptException(InvalidImageMessage, GenerationProviderFailureErrorCodes.InvalidResponse, false);
        }

        return new GenerationAttemptException(
            InvalidImageMessage, GenerationProviderFailureErrorCodes.InvalidResponse, false, exception);
    }

    internal async Task<byte[]?> ReadAsync(string home, LocalCodexTurnResult turn, CancellationToken ct)
    {
        if (turn.Images.Count == 0)
        {
            return null;
        }

        if (turn.Images.Count == 1)
        {
            return await ReadImageAsync(home, turn.ThreadId, turn.Images[0], ct).ConfigureAwait(false);
        }

        try
        {
            await using ProviderResponseImageBuffer images = new();
            long totalBytes = 0;

            foreach (JsonElement image in turn.Images)
            {
                byte[] bytes = await ReadImageAsync(home, turn.ThreadId, image, ct).ConfigureAwait(false);
                totalBytes += bytes.Length;

                if (totalBytes > LocalCodexImageLimits.MaximumImageBytes)
                {
                    throw CreateInvalidImageException();
                }

                await images.AppendAsync(bytes, ct).ConfigureAwait(false);
                images.CompleteImage();
            }

            using MemoryStream output = new();
            await images.CopyToAsync(output, LocalCodexImageLimits.MaximumImageBytes, ct).ConfigureAwait(false);

            return output.ToArray();
        }
        catch (Exception exception) when (exception is InvalidDataException or IOException or OverflowException)
        {
            throw CreateInvalidImageException(exception);
        }
    }

    private async Task<byte[]> ReadImageAsync(string home, string threadId, JsonElement image, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        if (image.TryGetProperty("result", out JsonElement inline)
            && inline.ValueKind == JsonValueKind.String
            && inline.GetString() is { Length: > 0 and <= LocalCodexImageLimits.MaximumBase64Length } encoded)
        {
            try
            {
                byte[] bytes = Convert.FromBase64String(encoded);

                return bytes.Length <= LocalCodexImageLimits.MaximumImageBytes ? bytes : throw CreateInvalidImageException();
            }
            catch (FormatException exception)
            {
                throw CreateInvalidImageException(exception);
            }
        }

        if (!Guid.TryParse(threadId, out _)
            || !image.TryGetProperty("savedPath", out JsonElement savedPath)
            || savedPath.ValueKind != JsonValueKind.String
            || savedPath.GetString() is not { Length: > 0 } path
            || !Path.IsPathFullyQualified(path))
        {
            throw CreateInvalidImageException();
        }

        string directory = LocalCodexAppServer.GetGeneratedImageDirectory(home, threadId);

        if (!_streams.TryOpenExistingFileForRead(
            path, new[] { directory }, directory, UntrustedImagePath, out FileStream? stream, out _)
            || stream is null)
        {
            throw CreateInvalidImageException();
        }

        await using (stream.ConfigureAwait(false))
        {
            long length = stream.Length;

            if (length is <= 0 or > LocalCodexImageLimits.MaximumImageBytes)
            {
                throw CreateInvalidImageException();
            }

            byte[] bytes = new byte[(int)length];
            await stream.ReadExactlyAsync(bytes, ct).ConfigureAwait(false);

            return bytes;
        }
    }
}
