namespace BelfProctor.Models.Platform;

public sealed record EmployeeSession(
    string Token,
    string EmployeeId,
    string DisplayName,
    string Email,
    string Role,
    string OrganizationId,
    string OrganizationName,
    string OrganizationSlug,
    string DeviceOwnership,
    IReadOnlySet<string> LicensedModules,
    LicenseLease LicenseLease);

public sealed record DeviceEnrollmentReceipt(string Id, string Status, DateTimeOffset ExpiresAt);
public sealed record TeamMonitoringNotice(
    string OrganizationName, int? RetentionDays, string NoticeText, int NoticeVersion, DateTimeOffset UpdatedAt);

public sealed class ChatChannel
{
    public ChatChannel(
        string id,
        string name,
        string type,
        int memberCount,
        long lastSequence,
        long lastReadSequence,
        long unreadCount)
    {
        Id = id;
        Name = name;
        Type = type;
        MemberCount = memberCount;
        LastSequence = lastSequence;
        LastReadSequence = lastReadSequence;
        UnreadCount = unreadCount;
    }

    public string Id { get; }
    public string Name { get; }
    public string Type { get; }
    public int MemberCount { get; }
    public long LastSequence { get; private set; }
    public long LastReadSequence { get; private set; }
    public long UnreadCount { get; private set; }
    public string DisplayName => UnreadCount > 0 ? $"{Name}  ({UnreadCount})" : Name;

    public void ApplyReadState(long lastSequence, long lastReadSequence, long unreadCount)
    {
        LastSequence = Math.Max(LastSequence, lastSequence);
        LastReadSequence = Math.Max(LastReadSequence, lastReadSequence);
        UnreadCount = Math.Max(0, unreadCount);
    }

    public void ApplyRemoteSequence(long sequence)
    {
        LastSequence = Math.Max(LastSequence, sequence);
        UnreadCount = Math.Max(0, LastSequence - LastReadSequence);
    }

    public void ApplyServerState(ChatChannel channel)
    {
        LastSequence = channel.LastSequence;
        LastReadSequence = channel.LastReadSequence;
        UnreadCount = channel.UnreadCount;
    }
}

public sealed record ChatReadState(long LastReadSequence, long UnreadCount);

public sealed record ChatMessage(
    string Id,
    string ChannelId,
    string AuthorId,
    string AuthorName,
    long Sequence,
    string Body,
    string? ReplyToId,
    DateTimeOffset CreatedAt,
    IReadOnlyList<ChatAttachment> Attachments,
    DateTimeOffset? EditedAt = null,
    DateTimeOffset? DeletedAt = null,
    int Version = 1,
    IReadOnlyList<string>? MentionIds = null);

public sealed record ChatAttachment(string FileId, string FileName, string MimeType, long SizeBytes);

public sealed record BelfCalendarAttendee(
    string EmployeeId, string Response, bool Required, BelfEmployeeDirectoryEntry Employee);

public sealed record BelfCalendarEvent(
    string Id, string OrganizerId, string Title, string? Description, string? Location,
    DateTimeOffset StartsAt, DateTimeOffset EndsAt, bool AllDay, string Timezone,
    string Visibility, DateTimeOffset? CancelledAt, int Version, string? MyResponse,
    BelfEmployeeDirectoryEntry Organizer, IReadOnlyList<BelfCalendarAttendee> Attendees);

public sealed record CorporateFile(
    string Id, string Name, string MimeType, long SizeBytes, string Sha256,
    string? FolderId, int VersionNumber, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? DeletedAt);

public sealed record CorporateFileFolder(
    string Id, string Name, string? ParentId, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

public sealed record CorporateFileVersion(
    string Id, int Version, string Name, string MimeType, long SizeBytes, string Sha256, DateTimeOffset CreatedAt);
