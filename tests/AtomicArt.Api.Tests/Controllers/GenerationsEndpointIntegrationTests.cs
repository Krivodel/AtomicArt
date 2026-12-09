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
        ApiContentRootTestFiles.CopyModelMetadata(contentRoot.DirectoryPath);
        ApiContentRootTestFiles.WriteAppSettings(contentRoot.DirectoryPath,
            ApiTestAppSettingsJson.Create(testGenerationEnabled: false, imagesDirectory: string.Empty));
        await using WebApplicationFactory<Program> factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseContentRoot(contentRoot.DirectoryPath);
                builder.ConfigureServices(services => services.ConfigureAll<HttpClientFactoryOptions>(options =>
                    options.HttpMessageHandlerBuilderActions.Add(handlerBuilder =>
                    {
                        handlerBuilder.PrimaryHandler = providerHandler.Object;
                    })));
            });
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

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        string boundary = response.Content.Headers.ContentType?.Parameters
            .Single(parameter => parameter.Name == "boundary").Value?.Trim('"')
            ?? throw new InvalidOperationException("The multipart response boundary is missing.");
        await using Stream responseStream = await response.Content.ReadAsStreamAsync(CancellationToken.None);
        MultipartReader reader = new(boundary, responseStream);
        MultipartSection imageSection = await reader.ReadNextSectionAsync(CancellationToken.None)
            ?? throw new InvalidOperationException("The generated image section is missing.");
        using JsonDocument imageDocument = await JsonDocument.ParseAsync(imageSection.Body, cancellationToken: CancellationToken.None);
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
        result?.ResultCount.Should().Be(1);
        result?.Price?.Amount.Should().Be(0.303m);
        (await reader.ReadNextSectionAsync(CancellationToken.None)).Should().BeNull();
        providerHandler.Protected().Verify("SendAsync", Times.Once(),
            ItExpr.Is<HttpRequestMessage>(request => request.RequestUri != null
                && request.RequestUri.AbsolutePath == "/api/v1/chat/completions"),
            ItExpr.IsAny<CancellationToken>());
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
