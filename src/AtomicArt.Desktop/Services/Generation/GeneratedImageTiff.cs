using ImageMagick;
using Pica.Viewer.Services;
using SkiaSharp;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

internal static class GeneratedImageTiff
{
    internal const long MaximumDecodedBytes = 512L * 1024 * 1024;
    internal const string ContentType = PicaImageFormats.TiffContentType;
    internal const string Extension = PicaImageFormats.TiffExtension;
    internal const string AtlasDocumentName = "AtomicArt.Atlas.v1";

    private const int BytesPerPixel = 4;
    private const int CopyBufferSize = 65536;
    private const int PngEncodingQuality = 100;
    private const string AtlasMarkerAttribute = "tiff:document";

    internal static bool IsTiff(ReadOnlySpan<byte> bytes)
    {
        return bytes.StartsWith("II*\0"u8) || bytes.StartsWith("MM\0*"u8);
    }

    internal static bool IsTiff(Stream source)
    {
        source.Position = 0;
        Span<byte> signature = stackalloc byte[4];
        int length = source.Read(signature);
        source.Position = 0;
        return IsTiff(signature[..length]);
    }

    internal static bool IsTiffFile(string path)
    {
        string extension = Path.GetExtension(path);
        return string.Equals(extension, Extension, StringComparison.OrdinalIgnoreCase)
            || string.Equals(extension, PicaImageFormats.TifExtension, StringComparison.OrdinalIgnoreCase);
    }

    internal static async Task WriteAsync(IReadOnlyList<Stream> sources, Stream destination, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentNullException.ThrowIfNull(destination);

        if (sources.Count is < 1 or > ProviderResponseImageBuffer.MaximumImageCount)
        {
            throw new InvalidDataException("The image collection has an invalid page count.");
        }

        try
        {
            await WriteCoreAsync(sources, destination, ct).ConfigureAwait(false);
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException("The image collection contains damaged image data.", exception);
        }
    }

    internal static MagickImageCollection ReadMetadata(Stream source, CancellationToken ct)
    {
        source.Position = 0;
        MagickImageCollection pages = new();

        try
        {
            pages.Ping(source, new MagickReadSettings
            {
                Format = MagickFormat.Tiff,
                FrameCount = ProviderResponseImageBuffer.MaximumImageCount + 2
            });
            ct.ThrowIfCancellationRequested();

            int maximumPageCount = ProviderResponseImageBuffer.MaximumImageCount + (HasAtlas(pages) ? 1 : 0);

            if (pages.Count < 1 || pages.Count > maximumPageCount)
            {
                throw new InvalidDataException("The image container has an invalid page count.");
            }

            long decodedBytes = pages.Sum(page => checked((long)page.Width * page.Height * BytesPerPixel));
            EnsureDecodedSize(decodedBytes);
            return pages;
        }
        catch (MagickException exception)
        {
            pages.Dispose();
            throw new InvalidDataException("The image container is invalid.", exception);
        }
        catch
        {
            pages.Dispose();
            throw;
        }
    }

    internal static SKSizeI ReadAtlasSize(Stream source, CancellationToken ct)
    {
        using MagickImageCollection metadata = ReadMetadata(source, ct);

        if (HasAtlas(metadata))
        {
            return new SKSizeI(checked((int)metadata[0].Width), checked((int)metadata[0].Height));
        }

        (int _, SKImageInfo layout, int _, int _) = CalculateAtlasLayout(metadata, long.MaxValue);
        return new SKSizeI(layout.Width, layout.Height);
    }

    internal static byte[] ReadPagePng(Stream source, int index, CancellationToken ct)
    {
        using MagickImage page = ReadPage(source, index, ct);
        return page.ToByteArray(MagickFormat.Png);
    }

    internal static byte[] ReadAtlasPng(Stream source, CancellationToken ct)
    {
        using MagickImageCollection metadata = ReadMetadata(source, ct);

        if (HasAtlas(metadata))
        {
            return ReadPagePng(source, 0, ct);
        }

        using SKData atlas = CreateAtlasPng(source, null, ct);
        return atlas.ToArray();
    }

    internal static SKData CreateAtlasPng(Stream source, int? shortSidePixels, CancellationToken ct,
        int? maximumLongSidePixels = null)
    {
        try
        {
            using SKBitmap atlas = RenderAtlas(source, shortSidePixels, ct, maximumLongSidePixels);
            using SKImage image = SKImage.FromBitmap(atlas);
            return image.Encode(SKEncodedImageFormat.Png, PngEncodingQuality)
                ?? throw new InvalidDataException("The collection preview could not be encoded.");
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException("The image container has an invalid page.", exception);
        }
    }

    internal static IReadOnlyList<AttachedImageDto> ExtractPages(AttachedImageDto container, CancellationToken ct,
        int maximumPageCount = ProviderResponseImageBuffer.MaximumImageCount)
    {
        using MemoryStream source = new(container.Content, writable: false);
        using MagickImageCollection metadata = ReadMetadata(source, ct);
        int firstPageIndex = HasAtlas(metadata) ? 1 : 0;

        if (metadata.Count - firstPageIndex > maximumPageCount)
        {
            throw new InvalidDataException("The image collection exceeds the attachment count limit.");
        }

        List<AttachedImageDto> pages = [];

        for (int index = firstPageIndex; index < metadata.Count; index++)
        {
            pages.Add(new AttachedImageDto($"{Path.GetFileNameWithoutExtension(container.FileName)}-{index - firstPageIndex + 1}.png",
                GenerationImageContentTypes.Png, ReadPagePng(source, index, ct)));
        }

        return pages;
    }

    internal static async Task ExtractOriginalPagesAsync(Stream source, ProviderResponseImageBuffer destination, CancellationToken ct)
    {
        using MagickImageCollection metadata = ReadMetadata(source, ct);
        int firstPageIndex = HasAtlas(metadata) ? 1 : 0;

        if (firstPageIndex == metadata.Count)
        {
            throw new InvalidDataException("The stored TIFF does not contain original images.");
        }

        for (int index = firstPageIndex; index < metadata.Count; index++)
        {
            ct.ThrowIfCancellationRequested();
            using MagickImage page = ReadPage(source, index, ct);
            GenerationPngImageEncoder.Configure(page);

            try
            {
                await page.WriteAsync(destination.BeginImage(), MagickFormat.Png, ct).ConfigureAwait(false);
            }
            catch (MagickException exception)
            {
                throw new InvalidDataException("The stored TIFF page could not be converted to PNG.", exception);
            }

            destination.CompleteImage();
        }
    }

    private static async Task WriteCoreAsync(IReadOnlyList<Stream> sources, Stream destination, CancellationToken ct)
    {
        using MagickImageCollection pages = new();
        long decodedBytes = 0;

        foreach (Stream source in sources)
        {
            ct.ThrowIfCancellationRequested();
            source.Position = 0;
            using SKManagedStream input = new(source, disposeManagedStream: false);
            using SKCodec codec = SKCodec.Create(input)
                ?? throw new InvalidDataException("The image collection contains an unsupported image.");
            MagickFormat format = codec.EncodedFormat switch
            {
                SKEncodedImageFormat.Png => MagickFormat.Png,
                SKEncodedImageFormat.Jpeg => MagickFormat.Jpeg,
                SKEncodedImageFormat.Webp => MagickFormat.WebP,
                SKEncodedImageFormat.Gif => MagickFormat.Gif,
                _ => throw new InvalidDataException("The image collection contains an unsupported image.")
            };
            decodedBytes = checked(decodedBytes + (long)codec.Info.Width * codec.Info.Height * BytesPerPixel);
            EnsureDecodedSize(decodedBytes);
            source.Position = 0;
            MagickImage page = new(source, new MagickReadSettings { Format = format, FrameCount = 1 });
            ConfigurePage(page);
            pages.Add(page);
        }

        (int _, SKImageInfo atlasLayout, int _, int _) = CalculateAtlasLayout(pages, MaximumDecodedBytes);
        EnsureDecodedSize(checked(decodedBytes + (long)atlasLayout.Width * atlasLayout.Height * BytesPerPixel));
        using MemoryStream atlasContent = new();
        await GeneratedImageAtlas.WriteAsync(sources, atlasContent, MaximumDecodedBytes, ct).ConfigureAwait(false);
        atlasContent.Position = 0;
        MagickImage atlas = new(atlasContent, new MagickReadSettings { Format = MagickFormat.Png, FrameCount = 1 });
        ConfigurePage(atlas);
        pages.Insert(0, atlas);
        pages[0].SetArtifact(AtlasMarkerAttribute, AtlasDocumentName);

        string path = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        await using FileStream encoded = new(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None,
            CopyBufferSize, FileOptions.Asynchronous | FileOptions.DeleteOnClose);
        pages.Write(encoded, MagickFormat.Tiff);
        ct.ThrowIfCancellationRequested();
        encoded.Position = 0;
        await encoded.CopyToAsync(destination, ct).ConfigureAwait(false);
    }

    private static MagickImage ReadPage(Stream source, int index, CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(index);
        ct.ThrowIfCancellationRequested();
        source.Position = 0;

        try
        {
            return new MagickImage(source, new MagickReadSettings
            {
                Format = MagickFormat.Tiff,
                FrameIndex = (uint)index,
                FrameCount = 1
            });
        }
        catch (MagickException exception)
        {
            throw new InvalidDataException("The image container has an invalid page.", exception);
        }
    }

    private static SKBitmap RenderAtlas(Stream source, int? shortSidePixels, CancellationToken ct, int? maximumLongSidePixels = null)
    {
        using MagickImageCollection metadata = ReadMetadata(source, ct);
        bool hasAtlas = HasAtlas(metadata);
        (int columns, SKImageInfo layout, int cellWidth, int cellHeight) = hasAtlas
            ? (1, new SKImageInfo(checked((int)metadata[0].Width), checked((int)metadata[0].Height)),
                checked((int)metadata[0].Width), checked((int)metadata[0].Height))
            : CalculateAtlasLayout(metadata, shortSidePixels.HasValue ? long.MaxValue : MaximumDecodedBytes);
        double scale = shortSidePixels is int pixels
            ? Math.Min(1d, (double)pixels / Math.Min(layout.Width, layout.Height))
            : 1d;
        if (maximumLongSidePixels is int maximumLongSide)
        {
            scale = Math.Min(scale, (double)maximumLongSide / Math.Max(layout.Width, layout.Height));
        }

        SKBitmap bitmap = new(Math.Max(1, (int)Math.Round(layout.Width * scale)),
            Math.Max(1, (int)Math.Round(layout.Height * scale)), SKColorType.Rgba8888, SKAlphaType.Premul);

        try
        {
            using SKCanvas canvas = new(bitmap);
            canvas.Clear(SKColors.Transparent);

            int pageCount = hasAtlas ? 1 : metadata.Count;

            for (int index = 0; index < pageCount; index++)
            {
                using MagickImage page = ReadPage(source, index, ct);
                float x = (float)(index % columns * cellWidth * scale);
                float y = (float)(index / columns * cellHeight * scale);
                float width = (float)(page.Width * scale);
                float height = (float)(page.Height * scale);
                page.Resize((uint)Math.Max(1, (int)Math.Ceiling(width)), (uint)Math.Max(1, (int)Math.Ceiling(height)));
                using SKImage image = SKImage.FromEncodedData(page.ToByteArray(MagickFormat.Png))
                    ?? throw new InvalidDataException("The image container has an invalid page.");
                canvas.DrawImage(image, SKRect.Create(x, y, width, height), new SKSamplingOptions(SKFilterMode.Linear));
            }

            ct.ThrowIfCancellationRequested();
            return bitmap;
        }
        catch
        {
            bitmap.Dispose();
            throw;
        }
    }

    private static void EnsureDecodedSize(long bytes)
    {
        if (bytes <= 0 || bytes > MaximumDecodedBytes)
        {
            throw new InvalidDataException("The image container exceeds the decoded pixel memory budget.");
        }
    }

    private static bool HasAtlas(MagickImageCollection pages)
    {
        return pages.Count > 0 && string.Equals(pages[0].GetAttribute(AtlasMarkerAttribute), AtlasDocumentName, StringComparison.Ordinal);
    }

    private static void ConfigurePage(MagickImage page)
    {
        page.Settings.Compression = CompressionMethod.Zip;
        page.Settings.SetDefine(MagickFormat.Tiff, "alpha", "unassociated");
    }

    private static (int Columns, SKImageInfo Layout, int CellWidth, int CellHeight) CalculateAtlasLayout(
        MagickImageCollection metadata, long maximumBytes)
    {
        int cellWidth = checked((int)metadata.Max(page => page.Width));
        int cellHeight = checked((int)metadata.Max(page => page.Height));
        (int columns, SKImageInfo layout) = GeneratedImageAtlas.CalculateLayout(metadata.Count, cellWidth, cellHeight, maximumBytes);
        return (columns, layout, cellWidth, cellHeight);
    }
}
