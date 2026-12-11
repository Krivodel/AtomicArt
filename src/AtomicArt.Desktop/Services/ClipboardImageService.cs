using Microsoft.Extensions.Logging;

using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Pica.Viewer.Services;

using AtomicArt.Desktop.Services.Windows;
using AtomicArt.Desktop.Services.Generation;
using AtomicArt.Desktop.Services.Gallery.Thumbnails;

namespace AtomicArt.Desktop.Services;

public sealed class ClipboardImageService :
    IClipboardImageService,
    IClipboardAttachmentService,
    ITextClipboardService
{
    private const string ClipboardImageFileName = "clipboard.png";

    private readonly AttachedImageFileReader _fileReader;
    private readonly IPlatformClipboardImageReader _platformImageReader;
    private readonly ILogger<ClipboardImageService> _logger;
    private readonly IClipboardImageCopier _imageCopier;
    private readonly TiffAtlasPreviewCache _collections;
    private IClipboard? _clipboard;
    private IStorageProvider? _storageProvider;

    public ClipboardImageService(
        AttachedImageFileReader fileReader,
        IPlatformClipboardImageReader platformImageReader,
        ILogger<ClipboardImageService> logger,
        IClipboardImageCopier imageCopier,
        TiffAtlasPreviewCache collections)
    {
        _fileReader = fileReader ?? throw new ArgumentNullException(nameof(fileReader));
        _platformImageReader = platformImageReader
            ?? throw new ArgumentNullException(nameof(platformImageReader));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _imageCopier = imageCopier ?? throw new ArgumentNullException(nameof(imageCopier));
        _collections = collections ?? throw new ArgumentNullException(nameof(collections));
    }

    public void Attach(IClipboard clipboard, IStorageProvider storageProvider)
    {
        ArgumentNullException.ThrowIfNull(clipboard);
        ArgumentNullException.ThrowIfNull(storageProvider);

        _clipboard = clipboard;
        _storageProvider = storageProvider;
    }

    public async Task SetTextAsync(string text, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(text);
        ct.ThrowIfCancellationRequested();

        IClipboard clipboard = _clipboard
            ?? throw new InvalidOperationException("Clipboard is not attached.");

        await clipboard.SetTextAsync(text).ConfigureAwait(false);
        ct.ThrowIfCancellationRequested();
    }

    public async Task SetImageAsync(string imagePath, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(imagePath);
        ct.ThrowIfCancellationRequested();

        IClipboard clipboard = _clipboard
            ?? throw new InvalidOperationException("Clipboard is not attached.");
        IStorageProvider storageProvider = _storageProvider
            ?? throw new InvalidOperationException("Storage provider is not attached.");
        if (GeneratedImageTiff.IsTiffFile(imagePath))
        {
            await _imageCopier.CopyFileAsync(
                operationCt => _collections.GetFullAtlasAsync(imagePath, operationCt),
                clipboard, storageProvider, ct).ConfigureAwait(false);
        }
        else
        {
            await _imageCopier.CopyFileAsync(imagePath, clipboard, storageProvider, ct).ConfigureAwait(false);
        }
        ct.ThrowIfCancellationRequested();
    }

    public async Task<ImageAttachmentInput?> TryGetImageAsync(
        int maxInputBytes,
        CancellationToken ct)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxInputBytes);
        ct.ThrowIfCancellationRequested();

        if (_clipboard is null)
        {
            _logger.LogDebug("Clipboard image read skipped because clipboard is not attached.");
            return null;
        }

        using IAsyncDataTransfer? dataTransfer = await _clipboard
            .TryGetDataAsync()
            .ConfigureAwait(false);

        if (dataTransfer is null)
        {
            _logger.LogDebug("Clipboard contained no transferable data.");
            return null;
        }

        IReadOnlyList<IStorageItem>? storageItems = await dataTransfer
            .TryGetFilesAsync()
            .ConfigureAwait(false);
        IStorageFile? file = storageItems?
            .OfType<IStorageFile>()
            .FirstOrDefault();

        if (file is not null)
        {
            ImageAttachmentInput? fileInput = _fileReader.TryCaptureInput(file, maxInputBytes);

            if (fileInput is not null)
            {
                _logger.LogInformation("Clipboard image will be read from a storage item.");
                return fileInput;
            }
        }

        TransferredImageContent? encodedImage = await ImageDataTransferContentReader
            .TryGetEncodedImageAsync(dataTransfer)
            .ConfigureAwait(false);

        if (encodedImage is not null)
        {
            _logger.LogInformation(
                "Clipboard encoded image content read with {SizeBytes} bytes and content type {ContentType}.",
                encodedImage.Content.LongLength,
                encodedImage.Format.ContentType);

            return ImageAttachmentInputFactory.CreateEncoded(
                Path.GetFileNameWithoutExtension(ClipboardImageFileName),
                encodedImage.Format,
                encodedImage.Content,
                maxInputBytes);
        }

        Bitmap? bitmap = await dataTransfer
            .TryGetBitmapAsync()
            .ConfigureAwait(false);

        if (bitmap is null)
        {
            ImageAttachmentInput? fallbackInput = await _platformImageReader
                .TryGetImageAsync(maxInputBytes, ct)
                .ConfigureAwait(false);

            if (fallbackInput is null)
            {
                _logger.LogDebug("Clipboard contained no supported image representation.");
                return null;
            }

            _logger.LogInformation(
                "Clipboard image was read through the platform fallback.");
            return fallbackInput;
        }

        _logger.LogInformation("Clipboard bitmap image will be encoded on demand.");
        return ImageAttachmentInputFactory.CreateBitmap(
            ClipboardImageFileName,
            bitmap,
            maxInputBytes);
    }
}
