using FluentAssertions;
using Xunit;

using AtomicArt.Desktop.Services.Gallery.State;
using AtomicArt.Desktop.Services.Generation;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed class GenerationChatIdentityTests
{
    private static readonly Guid CardId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid ResponseId = Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly DateTime CreatedAtUtc = new(2026, 12, 13, 3, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetResponseId_WithCard_ReadsOnlyRecordedIds(bool recordedResponse)
    {
        GenerationImageFileNamePolicy names = new();
        GenerationReference[] images = new GenerationReference[]
        {
            new("first", names.BuildFileName(ResponseId, CardId, ".png"), "image/png"),
            new("second", "second.png", "image/png")
        };
        GalleryItemState card = new()
        {
            Id = CardId,
            ImagePath = images[0].FileName,
            ChatGroup = new GenerationChatGroup(ResponseId, CardId, ResponseId, Array.Empty<string>()),
            ChatResult = new GenerationChatResult("Two images", images[0])
            {
                Images = images,
                ResponseId = recordedResponse ? ResponseId : null
            }
        };

        Guid identity = GenerationChatIdentity.GetResponseId(card);

        identity.Should().Be(recordedResponse ? ResponseId : CardId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GetResponseId_WithMessage_DoesNotDeriveIdentityFromImageFileName(bool recordedResponse)
    {
        GenerationImageFileNamePolicy names = new();
        GenerationChatMessage message = new(true, "Reply", CreatedAtUtc,
            new GenerationReference[] { new("image", names.BuildFileName(ResponseId, CardId, ".png"), "image/png") })
        {
            ResponseId = recordedResponse ? ResponseId : null,
            SourceCardId = CardId
        };

        Guid? identity = GenerationChatIdentity.GetResponseId(message);

        identity.Should().Be(recordedResponse ? ResponseId : CardId);
    }
}
