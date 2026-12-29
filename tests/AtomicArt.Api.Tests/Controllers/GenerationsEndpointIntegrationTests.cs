using System.Net;
using System.Text;
using System.Text.Json;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

using FluentAssertions;
using Moq;
using Moq.Protected;
using Xunit;

using AtomicArt.Api.Tests.ModelMetadata;
using AtomicArt.Contracts.Generation;
using AtomicArt.Tests.Common;
using AtomicArt.Tests.Common.Generation;

namespace AtomicArt.Api.Tests.Controllers;

public sealed class GenerationsEndpointIntegrationTests
{
    private static readonly Guid LogicalGenerationId =
        Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task PostAsync_WithNanoBanana3Images_CompletesMultipartResponseWithoutSynchronousIo()
    {
        string base64Content = Convert.ToBase64String(GenerationImageTestData.ValidPngBytes);
        string providerResponseJson = JsonSerializer.Serialize(new
        {
            model = GenerationProviderModelIds.NanoBanana3,
            choices = new[]
            {
                new
                {
                    finish_reason = "stop",
                    message = new
                    {
                        images = new[]
                        {
                            new { image_url = new { url = $"data:image/png;base64,{base64Content}" } },
                            new { image_url = new { url = $"data:image/png;base64,{base64Content}" } }
                        }
                    }
                }
            },
            usage = new { cost = 0.303m }
        });
        Mock<HttpMessageHandler> providerHandler = new(MockBehavior.Strict);
        providerHandler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .ReturnsAsync(() => new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(providerResponseJson, Encoding.UTF8, "application/json")
            });
        using TemporaryDirectory contentRoot = new(
            TestDirectories.GetUniqueAssemblyDirectoryPath(typeof(GenerationsEndpointIntegrationTests)));
        await using WebApplicationFactory<Program> factory = CreateFactory(contentRoot, providerHandler.Object);
        using HttpClient client = factory.CreateClient();
        factory.Server.AllowSynchronousIO = false;
        client.DefaultRequestHeaders.Add(GenerationApiRoutes.ProviderApiKeyHeaderName, TestGenerationCredentials.ProviderCredential);
        GenerationRequestMetadataDto metadata = new(
            LogicalGenerationId, 1, "openrouter-nano-banana-3", "Разложи картинку на объекты",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("auto"),
                [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("1K"),
                [GenerationParameterNames.ThinkingLevel] = JsonSerializer.SerializeToElement("medium")
            },
            Array.Empty<GenerationAttachmentMetadataDto>());
        using MultipartFormDataContent content = CreateMetadataContent(metadata);

        using HttpResponseMessage response = await client.PostAsync(
            $"/{GenerationApiRoutes.Generations}", content, CancellationToken.None);

        GenerationAttemptMetadataDto result = await ReadImageResponseAsync(response, base64Content);
        result?.ResultCount.Should().Be(1);
        result?.Price?.Amount.Should().Be(0.303m);
        providerHandler.Protected().Verify("SendAsync", Times.Once(),
            ItExpr.Is<HttpRequestMessage>(request => request.RequestUri != null
                && request.RequestUri.AbsolutePath == "/api/v1/chat/completions"),
            ItExpr.IsAny<CancellationToken>());
    }

    [Theory]
    [InlineData("gpt-image-2-6-sunburst", GenerationProviderModelIds.DirectGptImage26Sunburst, 0, null)]
    [InlineData("gpt-image-2-6-flare", GenerationProviderModelIds.DirectGptImage26Flare, 1, null)]
    [InlineData("gpt-image-2-6-flare", GenerationProviderModelIds.DirectGptImage26Flare, 2, GenerationEditLayerKind.Mask)]
    [InlineData("gpt-image-2-6-sunburst", GenerationProviderModelIds.DirectGptImage26Sunburst, 2, GenerationEditLayerKind.Markup)]
    public async Task PostAsync_WithOpenAIImages_SendsStatelessRequestAndChargesReturnedUsageOnce(
        string modelId,
        string providerModelId,
        int referenceCount,
        GenerationEditLayerKind? editLayer)
    {
        byte[] image = GenerationImageTestData.ValidPngBytes;
        string base64Content = Convert.ToBase64String(image);
        List<GenerationAttachmentMetadataDto> attachments = Enumerable.Range(0, referenceCount)
            .Select(index => new GenerationAttachmentMetadataDto(
                index, $"reference-{index}.png", GenerationImageContentTypes.Png, image.Length, 1, 1)).ToList();
        if (editLayer.HasValue)
        {
            attachments.Add(new GenerationAttachmentMetadataDto(
                referenceCount, "edit.png", GenerationImageContentTypes.Png, image.Length, 1, 1, editLayer));
        }

        string responseJson = JsonSerializer.Serialize(new
        {
            data = Enumerable.Repeat(new { b64_json = base64Content, encrypted_edit_state = new string('s', 100_000) }, 2),
            output_format = "png",
            usage = new
            {
                total_tokens = 250,
                input_tokens = 50,
                input_tokens_details = new { image_tokens = 40, text_tokens = 10 },
                output_tokens = 200
            }
        });
        Mock<HttpMessageHandler> providerHandler = new(MockBehavior.Strict);
        providerHandler.Protected()
            .Setup<Task<HttpResponseMessage>>("SendAsync", ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>())
            .Returns(async (HttpRequestMessage request, CancellationToken ct) =>
            {
                await VerifyOpenAIRequestAsync(request, providerModelId, referenceCount, editLayer, image, ct);

                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(responseJson, Encoding.UTF8, "application/json")
                };
            });
        using TemporaryDirectory contentRoot = new(
            TestDirectories.GetUniqueAssemblyDirectoryPath(typeof(GenerationsEndpointIntegrationTests)));
        await using WebApplicationFactory<Program> factory = CreateFactory(contentRoot, providerHandler.Object);
        using HttpClient client = factory.CreateClient();
        factory.Server.AllowSynchronousIO = false;
        client.DefaultRequestHeaders.Add(GenerationApiRoutes.ProviderApiKeyHeaderName, TestGenerationCredentials.ProviderCredential);
        GenerationRequestMetadataDto metadata = new(
            LogicalGenerationId, 1, modelId, "Перекрась дом",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal)
            {
                [GenerationParameterNames.AspectRatio] = JsonSerializer.SerializeToElement("16:9"),
                [GenerationParameterNames.Resolution] = JsonSerializer.SerializeToElement("2K"),
                [GenerationParameterNames.Background] = JsonSerializer.SerializeToElement("transparent"),
                [GenerationParameterNames.Quality] = JsonSerializer.SerializeToElement("xhigh")
            },
            attachments);
        using MultipartFormDataContent content = CreateMetadataContent(metadata);

        foreach (GenerationAttachmentMetadataDto descriptor in metadata.Attachments)
        {
            ByteArrayContent attachment = new(image);
            attachment.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(descriptor.ContentType);
            content.Add(attachment, $"{GenerationApiRoutes.AttachmentPartNamePrefix}{descriptor.Index}", descriptor.FileName);
        }

        using HttpResponseMessage response = await client.PostAsync(
            $"/{GenerationApiRoutes.Generations}", content, CancellationToken.None);

        GenerationAttemptMetadataDto result = await ReadImageResponseAsync(response, base64Content);
        result.ResultCount.Should().Be(2);
        result.ContentTypes.Should().Equal(GenerationImageContentTypes.Png, GenerationImageContentTypes.Png);
        result.Price?.Amount.Should().Be(0.00637m);
        result.Usage?.TotalOutputTokens.Should().Be(200);
        providerHandler.Protected().Verify("SendAsync", Times.Once(),
            ItExpr.IsAny<HttpRequestMessage>(), ItExpr.IsAny<CancellationToken>());
    }

    private static async Task VerifyOpenAIRequestAsync(
        HttpRequestMessage request,
        string providerModelId,
        int referenceCount,
        GenerationEditLayerKind? editLayer,
        byte[] image,
        CancellationToken ct)
    {
        string action = referenceCount > 0 ? "edits" : "generations";
        request.RequestUri.Should().Be(new Uri($"https://api.openai.com/v1/images/{action}"));
        request.Headers.Authorization?.Scheme.Should().Be("Bearer");
        request.Headers.Authorization?.Parameter.Should().Be(TestGenerationCredentials.ProviderCredential);
        Dictionary<string, string> expected = new(StringComparer.Ordinal)
        {
            ["model"] = providerModelId, ["prompt"] = "Перекрась дом",
            ["size"] = "2560x1440", ["quality"] = "xhigh", ["complexity"] = "high",
            ["background"] = "transparent", ["output_format"] = "png", ["moderation"] = "low"
        };
        HttpContent content = request.Content ?? throw new InvalidOperationException();

        if (referenceCount == 0)
        {
            using JsonDocument document = JsonDocument.Parse(await content.ReadAsByteArrayAsync(ct));
            document.RootElement.EnumerateObject().ToDictionary(item => item.Name, item => item.Value.ToString())
                .Should().BeEquivalentTo(expected);

            return;
        }

        MultipartFormDataContent multipart = content.Should().BeOfType<MultipartFormDataContent>().Subject;
        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        List<string> files = [];

        foreach (HttpContent part in multipart)
        {
            string key = part.Headers.ContentDisposition?.Name?.Trim('"') ?? throw new InvalidOperationException();

            if (part.Headers.ContentDisposition?.FileName is null)
            {
                fields.Add(key, await part.ReadAsStringAsync(ct));
                continue;
            }

            files.Add(key);
            part.Headers.ContentType?.MediaType.Should().Be(GenerationImageContentTypes.Png);
            (await part.ReadAsByteArrayAsync(ct)).Should().Equal(image);
        }

        fields.Should().BeEquivalentTo(expected);
        List<string> expectedFiles = Enumerable.Repeat("image[]", referenceCount).ToList();
        if (editLayer.HasValue)
        {
            expectedFiles.Add(editLayer == GenerationEditLayerKind.Mask ? "mask" : "markup");
        }

        files.Should().Equal(expectedFiles);
    }

    private static WebApplicationFactory<Program> CreateFactory(
        TemporaryDirectory contentRoot, HttpMessageHandler providerHandler)
    {
        ApiContentRootTestFiles.CopyModelMetadata(contentRoot.DirectoryPath);
        ApiContentRootTestFiles.WriteAppSettings(contentRoot.DirectoryPath,
            ApiTestAppSettingsJson.Create(testGenerationEnabled: false, imagesDirectory: string.Empty));
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseContentRoot(contentRoot.DirectoryPath);
                builder.ConfigureServices(services => services.ConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                    {
                        handlerBuilder.PrimaryHandler = providerHandler;
                    })));
            });
    }

    private static async Task<GenerationAttemptMetadataDto> ReadImageResponseAsync(
        HttpResponseMessage response, string base64Content)
    {
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string boundary = response.Content.Headers.ContentType?.Parameters
            .Single(parameter => parameter.Name == "boundary").Value?.Trim('"')
            ?? throw new InvalidOperationException("The multipart response boundary is missing.");
        await using Stream responseStream = await response.Content.ReadAsStreamAsync(CancellationToken.None);
        MultipartReader reader = new(boundary, responseStream);
        MultipartSection imageSection = await reader.ReadNextSectionAsync(CancellationToken.None)
            ?? throw new InvalidOperationException("The generated image section is missing.");
        using JsonDocument imageDocument = await JsonDocument.ParseAsync(imageSection.Body, cancellationToken: CancellationToken.None);
        imageDocument.RootElement.GetRawText().Should().NotContain(new string('s', 100));
        JsonElement images = imageDocument.RootElement.GetProperty("data");
        images.GetArrayLength().Should().Be(2);
        images[0].GetProperty("b64_json").GetString().Should().Be(base64Content);
        images[1].GetProperty("b64_json").GetString().Should().Be(base64Content);
        MultipartSection metadataSection = await reader.ReadNextSectionAsync(CancellationToken.None)
            ?? throw new InvalidOperationException("The generation metadata section is missing.");
        GenerationAttemptMetadataDto? result = await JsonSerializer.DeserializeAsync<GenerationAttemptMetadataDto>(
            metadataSection.Body, new JsonSerializerOptions(JsonSerializerDefaults.Web), CancellationToken.None);
        result.Should().NotBeNull();
        result?.Status.Should().Be(GenerationItemStatus.Generated);
        (await reader.ReadNextSectionAsync(CancellationToken.None)).Should().BeNull();

        return result ?? throw new InvalidOperationException();
    }

    [Fact]
    public void CreateClient_WithGenerationRequestLimit_ConfiguresKestrelLimit()
    {
        using TemporaryDirectory contentRoot = new(
            TestDirectories.GetUniqueAssemblyDirectoryPath(
                typeof(GenerationsEndpointIntegrationTests)));
        ApiContentRootTestFiles.CopyModelMetadata(contentRoot.DirectoryPath);
        ApiContentRootTestFiles.WriteAppSettings(
            contentRoot.DirectoryPath,
            ApiTestAppSettingsJson.Create(
                testGenerationEnabled: false,
                imagesDirectory: string.Empty));
        using WebApplicationFactory<Program> factory =
            new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.UseContentRoot(contentRoot.DirectoryPath));

        using HttpClient client = factory.CreateClient();
        KestrelServerOptions options = factory.Services
            .GetRequiredService<IOptions<KestrelServerOptions>>()
            .Value;

        options.Limits.MaxRequestBodySize.Should().Be(1_048_576L);
    }

    [Fact]
    public async Task PostAsync_WithStreamingMultipartBody_DoesNotPreReadRequestBody()
    {
        using TemporaryDirectory contentRoot = new(
            TestDirectories.GetUniqueAssemblyDirectoryPath(
                typeof(GenerationsEndpointIntegrationTests)));
        ApiContentRootTestFiles.CopyModelMetadata(contentRoot.DirectoryPath);
        ApiContentRootTestFiles.WriteAppSettings(
            contentRoot.DirectoryPath,
            ApiTestAppSettingsJson.Create(
                testGenerationEnabled: false,
                imagesDirectory: string.Empty));
        await using WebApplicationFactory<Program> factory =
            new WebApplicationFactory<Program>()
                .WithWebHostBuilder(builder =>
                    builder.UseContentRoot(contentRoot.DirectoryPath));
        using HttpClient client = factory.CreateClient();
        using MultipartFormDataContent content = CreateRequestContent();

        using HttpResponseMessage response = await client.PostAsync(
            $"/{GenerationApiRoutes.Generations}",
            content,
            CancellationToken.None);
        string responseJson = await response.Content.ReadAsStringAsync();
        using JsonDocument document = JsonDocument.Parse(responseJson);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        document.RootElement
            .GetProperty(
                GenerationApiRoutes.ProblemDetailsErrorCodeExtensionName)
            .GetString()
            .Should()
            .Be(GenerationProtocolErrorCodes.ModelNotFound);
    }

    private static MultipartFormDataContent CreateRequestContent()
    {
        byte[] attachmentBytes =
        [
            0x89,
            0x50,
            0x4E,
            0x47,
            0x0D,
            0x0A,
            0x1A,
            0x0A
        ];
        GenerationRequestMetadataDto metadata = new(
            LogicalGenerationId,
            1,
            "missing-model",
            "Create an image",
            new Dictionary<string, JsonElement>(StringComparer.Ordinal),
            new List<GenerationAttachmentMetadataDto>
            {
                new(
                    0,
                    "reference.png",
                    GenerationImageContentTypes.Png,
                    attachmentBytes.LongLength)
            });
        MultipartFormDataContent content = CreateMetadataContent(metadata);
        ByteArrayContent attachmentContent = new(attachmentBytes);
        attachmentContent.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue(
                GenerationImageContentTypes.Png);
        content.Add(
            attachmentContent,
            $"{GenerationApiRoutes.AttachmentPartNamePrefix}0",
            "reference.png");

        return content;
    }

    private static MultipartFormDataContent CreateMetadataContent(GenerationRequestMetadataDto metadata)
    {
        string metadataJson = JsonSerializer.Serialize(metadata, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        MultipartFormDataContent content = new();
        content.Add(new StringContent(metadataJson, Encoding.UTF8, "application/json"), GenerationApiRoutes.MetadataPartName);
        return content;
    }
}
