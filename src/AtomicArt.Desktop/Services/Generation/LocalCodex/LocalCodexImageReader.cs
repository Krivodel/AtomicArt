using System.Text.Json;

using ImageMagick;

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

    internal async Task<IReadOnlyList<byte[]>> ReadAsync(string home, LocalCodexTurnResult turn, CancellationToken ct)
    {
        List<byte[]> images = [];
        long totalBytes = 0;

        foreach (JsonElement image in turn.Images)
        {
            byte[] bytes = await ReadImageAsync(home, turn, image, ct).ConfigureAwait(false);
            totalBytes += bytes.Length;

            if (totalBytes > LocalCodexImageLimits.MaximumImageBytes)
            {
                throw CreateInvalidImageException();
            }

            images.Add(bytes);
        }

        return images;
    }

    internal async Task<IReadOnlyList<EncodedGenerationImage>> ReadResultAsync(
        string home, LocalCodexTurnResult turn, IGenerationImageFormatRegistry formats, CancellationToken ct)
    {
        IReadOnlyList<byte[]> images = await ReadAsync(home, turn, ct).ConfigureAwait(false);
        List<EncodedGenerationImage> results = [];

        foreach (byte[] bytes in images)
        {
            IGenerationImageFormat format = formats.Formats.FirstOrDefault(candidate => candidate.MatchesSignature(bytes))
                ?? throw CreateInvalidImageException();

            try
            {
                using MemoryStream source = new(bytes, writable: false);
                MagickImageInfo info = new(source);
                results.Add(new EncodedGenerationImage(bytes, format.ContentType, format.Extension,
                    checked((int)info.Width), checked((int)info.Height)));
            }
            catch (MagickException exception)
            {
                throw CreateInvalidImageException(exception);
            }
        }

        return results;
    }

    private async Task<byte[]> ReadImageAsync(string home, LocalCodexTurnResult turn, JsonElement image, CancellationToken ct)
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

        if (image.TryGetProperty("imageFileIndex", out JsonElement fileIndex))
        {
            if (fileIndex.ValueKind != JsonValueKind.Number
                || !fileIndex.TryGetInt32(out int index) || index < 0 || index >= turn.ImageFilePaths.Count)
            {
                throw CreateInvalidImageException();
            }

            string filePath = turn.ImageFilePaths[index];
            string fileDirectory = Path.GetDirectoryName(filePath)
                ?? throw CreateInvalidImageException();
            return await ReadFileAsync(filePath, fileDirectory, ct).ConfigureAwait(false);
        }

        if (!Guid.TryParse(turn.ThreadId, out _)
            || !image.TryGetProperty("savedPath", out JsonElement savedPath)
            || savedPath.ValueKind != JsonValueKind.String
            || savedPath.GetString() is not { Length: > 0 } path
            || !Path.IsPathFullyQualified(path))
        {
            throw CreateInvalidImageException();
        }

        string directory = LocalCodexAppServer.GetGeneratedImageDirectory(home, turn.ThreadId);
        return await ReadFileAsync(path, directory, ct).ConfigureAwait(false);
    }

    private async Task<byte[]> ReadFileAsync(string path, string directory, CancellationToken ct)
    {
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
