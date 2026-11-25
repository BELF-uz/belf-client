using System.Text.Json;

namespace BelfProctor.Models.Platform;

public sealed record BelfNotification(
    string Id, string Kind, string Title, string Body, string TargetModule, string TargetId,
    JsonElement TargetData, int MergedCount, DateTimeOffset? MergedAt, DateTimeOffset? ReadAt,
    DateTimeOffset CreatedAt);

public sealed record BelfNotificationPage(IReadOnlyList<BelfNotification> Results, string? NextCursor);
public sealed record BelfNotificationCount(int Total, IReadOnlyDictionary<string, int> ByKind);
public sealed record BelfNotificationReadAll(int Count, DateTimeOffset ReadAt);
public sealed record BelfNotificationPreference(string Kind, bool InAppEnabled, bool Mandatory = false);
