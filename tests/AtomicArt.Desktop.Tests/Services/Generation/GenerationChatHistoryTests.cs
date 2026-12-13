using System.Text.Json;

using FluentAssertions;
using Xunit;

using AtomicArt.Contracts.Generation;
using AtomicArt.Desktop.Services.Generation;

namespace AtomicArt.Desktop.Tests.Services.Generation;

public sealed class GenerationChatHistoryTests
{
    [Fact]
    public void ForCard_WithRecordedConversationIdentity_UsesTheExactResponseFromItsCard()
    {
        Guid conversationId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        Guid responseId = Guid.Parse("22222222-2222-2222-2222-222222222222");
        GenerationChatHistory history = new(new GenerationChatMessage[]
        {
            new(true, "Legacy text reply", new DateTime(2026, 12, 13, 3, 0, 0, DateTimeKind.Utc), Array.Empty<GenerationReference>())
            {
                SourceCardId = conversationId,
                ResponseId = conversationId
            }
        }, includesCardTurn: true);

        GenerationChatHistory normalized = history.ForCard(conversationId, responseId);

        normalized.Messages[^1].ResponseId.Should().Be(responseId);
        normalized.Messages[^1].SourceCardId.Should().Be(conversationId);
        normalized.Messages[^1].Text.Should().Be("Legacy text reply");
        history.Messages[^1].ResponseId.Should().Be(conversationId);
    }

    [Fact]
    public void Constructor_WhenInputCollectionsChange_KeepsMessagesAndReferenceHashesConsistent()
    {
        GenerationReference reference = new("image-hash", "image.png", GenerationImageContentTypes.Png);
        GenerationReference[] images = [reference];
        using JsonDocument document = JsonDocument.Parse("""{"item":{"command":"Read imagegen/SKILL.md","aggregatedOutput":"Skill content"}}""");
        GenerationChatToolEvent[] toolEvents =
        [
            new GenerationChatToolEvent("item/completed", new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc), document.RootElement)
        ];
        GenerationChatMessage original = new(
            true, "Original", new DateTime(2026, 7, 1, 12, 0, 0, DateTimeKind.Utc), images) { ToolEvents = toolEvents };
        GenerationChatMessage[] messages = [original];
        GenerationChatHistory history = new(messages);

        images[0] = reference with { Hash = "replacement-hash" };
        messages[0] = original with { Text = "Replacement" };
        toolEvents[0] = toolEvents[0] with { Method = "replacement" };
        document.Dispose();

        history.Messages.Should().ContainSingle().Which.Text.Should().Be(original.Text);
        history.Messages[0].Images.Should().ContainSingle().Which.Should().Be(reference);
        history.ReferenceHashes.Should().Equal(reference.Hash);
        history.Messages[0].ToolEvents.Should().ContainSingle();
        history.Messages[0].ToolEvents?[0].Method.Should().Be("item/completed");
        history.Messages[0].ToolEvents?[0].Parameters.GetProperty("item").GetProperty("aggregatedOutput").GetString().Should()
            .Be("Skill content");
    }
}
