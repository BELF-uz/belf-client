using System.Text.Json;

namespace BelfProctor.Models.Platform;

public sealed record BelfSearchResult(
    string Kind, string Id, string Title, string Subtitle, string Snippet,
    DateTimeOffset OccurredAt, JsonElement Target);

public sealed record BelfSearchResponse(
    string Query, IReadOnlyList<BelfSearchResult> Results, bool Limited, string? NextCursor);
