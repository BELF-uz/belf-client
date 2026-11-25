namespace BelfProctor.Models.Platform;

public sealed record BelfProject(
    string Id, string Key, string Name, string? Description, string Status,
    string Role, int Version, int MemberCount, int TaskCount);

public sealed record BelfProjectTask(
    string Id, string ProjectId, string Key, int Number, string Title, string? Description,
    string Status, string Priority, int Version, DateTimeOffset? DueAt,
    ProjectPerson? Assignee, ProjectPerson Reporter, IReadOnlyList<BelfTaskAttachment>? Attachments,
    IReadOnlyList<BelfProjectLabel>? Labels, bool IsWatching = false, int WatcherCount = 0,
    ProjectTaskReference? ParentTask = null, BelfProjectSprint? Sprint = null,
    int SubtaskCount = 0, int BoardOrder = 0);

public sealed record ProjectPerson(string Id, string DisplayName);

public sealed record BelfProjectMember(
    string Id, string DisplayName, string Email, string Role, bool IsActive, DateTimeOffset JoinedAt);

public sealed record BelfEmployeeDirectoryEntry(string Id, string DisplayName, string Email, string Role);

public sealed record BelfTaskComment(
    string Id, string TaskId, string Body, DateTimeOffset CreatedAt, ProjectPerson Author);

public sealed record BelfTaskAuditEvent(
    string Id, string TaskId, string Action, System.Text.Json.JsonElement Changes,
    DateTimeOffset CreatedAt, ProjectPerson Actor);

public sealed record BelfTaskAttachment(
    string FileId, string FileName, string MimeType,
    [property: System.Text.Json.Serialization.JsonNumberHandling(System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString)] long SizeBytes,
    DateTimeOffset AttachedAt);

public sealed record BelfProjectLabel(string Id, string Name, string Color);

public sealed record ProjectTaskReference(string Id, int Number, string Key, string Title);

public sealed record BelfProjectSprint(
    string Id, string Name, string? Goal, string Status, DateTimeOffset? StartsAt,
    DateTimeOffset? EndsAt, SprintCount? Count = null);

public sealed record SprintCount(int Tasks);

public sealed record BelfProjectSavedView(
    string Id, string Name, System.Text.Json.JsonElement Filters);
