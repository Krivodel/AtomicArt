using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

using Microsoft.Extensions.Logging;

using SkiaSharp;

using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Paths;

namespace AtomicArt.Desktop.Services.Gallery.Thumbnails;

public sealed class TiffAtlasPreviewCache
{
    private readonly IAtomicArtDataPathProvider _paths;
    private readonly TrustedFileStreamFactory _streams;
    private readonly GalleryThumbnailSpecification _specification;
    private readonly IDataRootAccessCoordinator _accessCoordinator;
    private readonly ILogger<TiffAtlasPreviewCache> _logger;
    private readonly ConcurrentDictionary<string, Lazy<Task<string>>> _pending = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _creation = new(1, 1);

    public TiffAtlasPreviewCache(IAtomicArtDataPathProvider paths, TrustedFileStreamFactory streams,
        GalleryThumbnailSpecification specification, IDataRootAccessCoordinator accessCoordinator,
        ILogger<TiffAtlasPreviewCache> logger)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _streams = streams ?? throw new ArgumentNullException(nameof(streams));
        _specification = specification ?? throw new ArgumentNullException(nameof(specification));
        _accessCoordinator = accessCoordinator ?? throw new ArgumentNullException(nameof(accessCoordinator));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    internal Task<string> GetPreviewAsync(string sourcePath, CancellationToken ct)
    {
        return GetAsync(sourcePath, _specification.ShortSidePixels, ct);
    }

    internal Task<string> GetFullAtlasAsync(string sourcePath, CancellationToken ct)
    {
        return GetAsync(sourcePath, null, ct);
    }

    private async Task<string> GetAsync(string sourcePath, int? shortSide, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        ct.ThrowIfCancellationRequested();
        string key = $"{Path.GetFullPath(sourcePath)}|{shortSide}|atlas-v1";
        Lazy<Task<string>> pending = _pending.GetOrAdd(key,
            _ => new Lazy<Task<string>>(() => Task.Run(() => CreateAsync(sourcePath, key, shortSide, CancellationToken.None))));
        Task<string> creation = pending.Value;
        _ = RemoveCompletedAsync(key, pending, creation);

        return await creation.WaitAsync(ct).ConfigureAwait(false);
    }

    private async Task RemoveCompletedAsync(string key, Lazy<Task<string>> pending, Task<string> creation)
    {
        try
        {
            await creation.ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            _logger.LogDebug(exception, "Failed to create a cached TIFF atlas.");
        }
        finally
        {
            _pending.TryRemove(new KeyValuePair<string, Lazy<Task<string>>>(key, pending));
        }
    }

    private async Task<string> CreateAsync(string sourcePath, string key, int? shortSide, CancellationToken ct)
    {
        await _creation.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            using DataRootAccessLease lease = await _accessCoordinator.AcquireAccessAsync(ct).ConfigureAwait(false);
            string directory = _paths.ThumbnailsDirectory;
            string name = $"collection-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)))}.png";
            string path = Path.Combine(directory, name);
            string failure = TrustedPathGuard.CreateFailureMessage("Collection preview", AtomicArtPathNames.ThumbnailsDirectory);
            TrustedPathGuard.EnsureTrustedDirectoryExists(_paths, directory, failure);

            if (TryOpen(path, directory, failure, out FileStream? cached) && cached is not null)
            {
                cached.Dispose();
                return path;
            }

            if (!TryOpen(sourcePath, _paths.RootDirectory, failure, out FileStream? source) || source is null)
            {
                throw new IOException("The collection preview source is unavailable.");
            }

            using FileStream sourceStream = source;
            using SKData encoded = GeneratedImageTiff.CreateAtlasPng(sourceStream, shortSide, ct);
            string temporary = AtomicFileWriteTempPath.CreateSibling(directory, name);

            try
            {
                await using (FileStream output = _streams.CreateNewFileForWrite(directory, temporary, failure))
                {
                    using Stream data = encoded.AsStream();
                    await data.CopyToAsync(output, ct).ConfigureAwait(false);
                    await output.FlushAsync(ct).ConfigureAwait(false);
                }

                ct.ThrowIfCancellationRequested();
                TrustedPathGuard.ReplaceTrustedFile(directory, temporary, path, failure);
            }
            finally
            {
                DeleteTemporaryFile(temporary, directory, failure);
            }

            return path;
        }
        finally
        {
            _creation.Release();
        }
    }

    private bool TryOpen(string path, string directory, string failure, out FileStream? stream)
    {
        return _streams.TryOpenExistingFileForRead(path, new[] { directory }, _paths.RootDirectory,
            failure, out stream, out _);
    }

    private void DeleteTemporaryFile(string path, string directory, string failure)
    {
        try
        {
            TrustedPathGuard.DeleteTrustedFileIfExists(path, new[] { directory }, _paths.RootDirectory,
                resolved => TrustedPathGuard.EnsureInsideDirectory(directory, resolved, failure));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(exception, "Failed to delete a temporary TIFF atlas.");
        }
    }
}
