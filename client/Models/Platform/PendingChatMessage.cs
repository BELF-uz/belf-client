namespace BelfProctor.Models.Platform;

public sealed record PendingChatMessage(
    Guid ClientMessageId,
    string ChannelId,
    string Body,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> AttachmentIds,
    IReadOnlyList<string>? MentionIds = null);
