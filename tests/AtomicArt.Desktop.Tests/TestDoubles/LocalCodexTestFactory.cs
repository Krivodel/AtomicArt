using Microsoft.Extensions.Logging.Abstractions;

using AtomicArt.Desktop.Services;
using AtomicArt.Desktop.Services.Generation.LocalCodex;
using AtomicArt.Tests.Common.Generation;
using AtomicArt.Desktop.Tests.Services;

namespace AtomicArt.Desktop.Tests.TestDoubles;

internal static class LocalCodexTestFactory
{
    internal static ImageModelOptionCatalog CreateCatalog()
    {
        ImageModelOptionCatalog catalog = new(new LocalCodexSettings());
        catalog.Initialize(ApiModelMetadataTestCatalog.LoadCatalog());

        return catalog;
    }

    internal static LocalCodexAppServer CreateAppServer()
    {
        return new LocalCodexAppServer(NullLogger<LocalCodexAppServer>.Instance, CreateReferenceTool());
    }

    internal static LocalCodexImageReader CreateImageReader()
    {
        return new LocalCodexImageReader(TestApiConfiguration.CreateTrustedFileStreamFactory());
    }

    internal static LocalCodexProtocol CreateProtocol(TextReader input, TextWriter output, string? systemPrompt = null)
    {
        return new LocalCodexProtocol(input, output, CreateReferenceTool(), systemPrompt);
    }

    internal static LocalCodexSkillReferenceTool CreateReferenceTool()
    {
        return new LocalCodexSkillReferenceTool(
            TestApiConfiguration.CreateTrustedFileStreamFactory(), NullLogger<LocalCodexSkillReferenceTool>.Instance);
    }
}
