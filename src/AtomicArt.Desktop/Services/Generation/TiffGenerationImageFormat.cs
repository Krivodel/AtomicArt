using Pica.Viewer.Services;

using AtomicArt.Contracts.Generation;

namespace AtomicArt.Desktop.Services.Generation;

internal sealed class TiffGenerationImageFormat : GenerationImageFormat
{
    public TiffGenerationImageFormat()
        : base(new GenerationImageFileFormatDescriptor(GeneratedImageTiff.ContentType,
            new[] { GeneratedImageTiff.Extension, PicaImageFormats.TifExtension },
            new IReadOnlyList<GenerationImageFileSignaturePart>[]
            {
                new[] { new GenerationImageFileSignaturePart(0, "II*\0"u8.ToArray()) },
                new[] { new GenerationImageFileSignaturePart(0, "MM\0*"u8.ToArray()) }
            }))
    {
    }
}
