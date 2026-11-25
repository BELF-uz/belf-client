using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Http;
using System.Text.Json;
using System.IO;
using System.Security.Cryptography;
using BelfProctor.Models.Platform;

namespace BelfProctor.Services.Platform;

public sealed class BelfPlatformApi : IDisposable
{
    private readonly HttpClient _http;
    private readonly JsonSerializerOptions _json = new(JsonSerializerDefaults.Web);

    public BelfPlatformApi(string serverUrl)
    {
        var baseUrl = serverUrl.TrimEnd('/');
        if (baseUrl.EndsWith("/api", StringComparison.OrdinalIgnoreCase))
            baseUrl = baseUrl[..^4];
        _http = new HttpClient
        {
            BaseAddress = new Uri(baseUrl + "/api/"),
            Timeout = TimeSpan.FromSeconds(30),
        };
    }

    public async Task<EmployeeSession> LoginAsync(
        string organization,
        string email,
        string password,
        string clientId,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "employee-auth/login",
            new { organization, email, password, clientId },
            _json,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var payload = await response.Content.ReadFromJsonAsync<LoginResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер вернул пустой ответ.");
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.Token);
        return new EmployeeSession(
            payload.Token,
            payload.Employee.Id,
            payload.Employee.DisplayName,
            payload.Employee.Email,
            payload.Employee.Role,
            payload.Organization.Id,
            payload.Organization.Name,
            payload.Organization.Slug,
            payload.Device.Ownership,
            (payload.Modules ?? Array.Empty<string>()).ToHashSet(StringComparer.Ordinal),
            payload.LicenseLease);
    }

    public async Task<DeviceEnrollmentReceipt> RequestDeviceEnrollmentAsync(
        string organization,
        string email,
        string password,
        string clientId,
        string ownership,
        string hostname,
        string operatingSystem,
        int noticeVersion,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            "employee-auth/device-enrollment",
            new { organization, email, password, clientId, ownership, hostname, operatingSystem, noticeVersion, noticeAcknowledged = true },
            _json,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<DeviceEnrollmentReceipt>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул подтверждение запроса устройства.");
    }

    public async Task<TeamMonitoringNotice> GetTeamMonitoringNoticeAsync(
        string organization, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<TeamMonitoringNotice>(
            $"employee-auth/team-notice?organization={Uri.EscapeDataString(organization)}", _json, cancellationToken)
        ?? throw new InvalidOperationException("Сервер не вернул уведомление о мониторинге.");

    public async Task<LicenseLease> GetLicenseLeaseAsync(CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<LicenseLease>("employee-auth/license-lease", _json, cancellationToken)
        ?? throw new InvalidOperationException("Сервер не вернул лицензионную lease.");

    public async Task<BelfSearchResponse> SearchAsync(
        string query, IReadOnlyCollection<string>? kinds = null, int take = 30, string? cursor = null,
        CancellationToken cancellationToken = default)
    {
        var path = $"platform-search?q={Uri.EscapeDataString(query)}&take={Math.Clamp(take, 1, 50)}";
        if (kinds is { Count: > 0 })
            path += $"&kinds={Uri.EscapeDataString(string.Join(',', kinds))}";
        if (!string.IsNullOrWhiteSpace(cursor)) path += $"&cursor={Uri.EscapeDataString(cursor)}";
        return await _http.GetFromJsonAsync<BelfSearchResponse>(path, _json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул результаты поиска.");
    }

    public async Task<BelfNotificationPage> GetNotificationsAsync(
        bool unread = false, int take = 30, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var path = $"platform-notifications?unread={unread.ToString().ToLowerInvariant()}&take={Math.Clamp(take, 1, 100)}";
        if (!string.IsNullOrWhiteSpace(cursor)) path += $"&cursor={Uri.EscapeDataString(cursor)}";
        return await _http.GetFromJsonAsync<BelfNotificationPage>(path, _json, cancellationToken)
            ?? new BelfNotificationPage([], null);
    }

    public async Task<BelfNotificationCount> GetNotificationCountAsync(CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<BelfNotificationCount>("platform-notifications/unread-count", _json, cancellationToken)
        ?? new BelfNotificationCount(0, new Dictionary<string, int>());

    public async Task<BelfNotification> ReadNotificationAsync(string notificationId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-notifications/{Uri.EscapeDataString(notificationId)}/read", new { }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfNotification>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул уведомление.");
    }

    public async Task<BelfNotificationReadAll> ReadAllNotificationsAsync(CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("platform-notifications/read-all", new { }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfNotificationReadAll>(_json, cancellationToken)
            ?? new BelfNotificationReadAll(0, DateTimeOffset.UtcNow);
    }

    public async Task<IReadOnlyList<BelfNotificationPreference>> GetNotificationPreferencesAsync(
        CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfNotificationPreference>>(
            "platform-notifications/preferences", _json, cancellationToken) ?? [];

    public async Task<IReadOnlyList<BelfNotificationPreference>> SaveNotificationPreferencesAsync(
        IReadOnlyCollection<BelfNotificationPreference> preferences, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            "platform-notifications/preferences", new { preferences }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<List<BelfNotificationPreference>>(_json, cancellationToken) ?? [];
    }

    public async Task<IReadOnlyList<ChatChannel>> GetChannelsAsync(CancellationToken cancellationToken = default)
    {
        var rows = await _http.GetFromJsonAsync<List<ChannelResponse>>("messaging/channels", _json, cancellationToken)
            ?? new List<ChannelResponse>();
        return rows.Select(row => new ChatChannel(
            row.Id, row.Name, row.Type, row.MemberCount,
            ParseSequence(row.LastSequence), ParseSequence(row.LastReadSequence),
            ParseSequence(row.UnreadCount))).ToList();
    }

    public async Task<IReadOnlyList<ChatMessage>> GetMessagesAsync(
        string channelId,
        CancellationToken cancellationToken = default)
    {
        var path = $"messaging/channels/{Uri.EscapeDataString(channelId)}/messages";
        var rows = await _http.GetFromJsonAsync<List<MessageResponse>>(path, _json, cancellationToken)
            ?? new List<MessageResponse>();
        return rows.Select(row => new ChatMessage(
            row.Id, row.ChannelId, row.AuthorId, row.Author.DisplayName,
            ParseSequence(row.Sequence), row.Body, row.ReplyToId, row.CreatedAt,
            MapAttachments(row.Attachments), row.EditedAt, row.DeletedAt, row.Version, row.MentionIds)).ToList();
    }

    public async Task<IReadOnlyList<ChatMessage>> GetMessagesAfterAsync(
        string channelId,
        long sequence,
        CancellationToken cancellationToken = default)
    {
        var path = $"messaging/channels/{Uri.EscapeDataString(channelId)}/messages?afterSequence={sequence}";
        var rows = await _http.GetFromJsonAsync<List<MessageResponse>>(path, _json, cancellationToken)
            ?? new List<MessageResponse>();
        return rows.Select(row => new ChatMessage(
            row.Id, row.ChannelId, row.AuthorId, row.Author.DisplayName,
            ParseSequence(row.Sequence), row.Body, row.ReplyToId, row.CreatedAt,
            MapAttachments(row.Attachments), row.EditedAt, row.DeletedAt, row.Version, row.MentionIds)).ToList();
    }

    public async Task<ChatMessage> GetMessageAsync(string messageId, CancellationToken cancellationToken = default)
    {
        var row = await _http.GetFromJsonAsync<MessageResponse>(
            $"messaging/messages/{Uri.EscapeDataString(messageId)}", _json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул сообщение.");
        return new ChatMessage(row.Id, row.ChannelId, row.AuthorId, row.Author.DisplayName,
            ParseSequence(row.Sequence), row.Body, row.ReplyToId, row.CreatedAt, MapAttachments(row.Attachments),
            row.EditedAt, row.DeletedAt, row.Version, row.MentionIds);
    }

    public async Task<ChatMessage> SendMessageAsync(
        string channelId,
        string body,
        Guid clientMessageId,
        IReadOnlyCollection<string>? attachmentIds = null,
        IReadOnlyCollection<string>? mentionIds = null,
        CancellationToken cancellationToken = default)
    {
        var path = $"messaging/channels/{Uri.EscapeDataString(channelId)}/messages";
        using var response = await _http.PostAsJsonAsync(
            path, new { body, clientMessageId, attachmentIds = attachmentIds ?? Array.Empty<string>(), mentionIds = mentionIds ?? Array.Empty<string>() },
            _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<MessageResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул созданное сообщение.");
        return new ChatMessage(
            row.Id, row.ChannelId, row.AuthorId, row.Author.DisplayName,
            ParseSequence(row.Sequence), row.Body, row.ReplyToId, row.CreatedAt,
            MapAttachments(row.Attachments), row.EditedAt, row.DeletedAt, row.Version, row.MentionIds);
    }

    public async Task<IReadOnlyList<BelfEmployeeDirectoryEntry>> GetMessagingDirectoryAsync(
        CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfEmployeeDirectoryEntry>>(
            "messaging/directory", _json, cancellationToken) ?? [];

    public async Task<ChatChannel> OpenDirectChannelAsync(string employeeId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("messaging/direct", new { employeeId }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<DirectChannelResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул личный диалог.");
        return new ChatChannel(row.Id, row.Name, row.Type, 2, 0, 0, 0);
    }

    public async Task<ChatMessage> EditMessageAsync(string messageId, string body, int version,
        IReadOnlyCollection<string>? mentionIds = null, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch, $"messaging/messages/{Uri.EscapeDataString(messageId)}") {
            Content = JsonContent.Create(new { body, version, mentionIds = mentionIds ?? Array.Empty<string>() }, options: _json),
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return MapMessage(await response.Content.ReadFromJsonAsync<MessageResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул сообщение."));
    }

    public async Task<ChatMessage> DeleteMessageAsync(string messageId, int version, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"messaging/messages/{Uri.EscapeDataString(messageId)}") {
            Content = JsonContent.Create(new { version }, options: _json),
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return MapMessage(await response.Content.ReadFromJsonAsync<MessageResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул сообщение."));
    }

    public async Task<IReadOnlyList<BelfCalendarEvent>> GetCalendarEventsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken cancellationToken = default)
    {
        var path = $"platform-calendar?from={Uri.EscapeDataString(from.UtcDateTime.ToString("O"))}&to={Uri.EscapeDataString(to.UtcDateTime.ToString("O"))}";
        return await _http.GetFromJsonAsync<List<BelfCalendarEvent>>(path, _json, cancellationToken) ?? [];
    }

    public async Task<BelfCalendarEvent> CreateCalendarEventAsync(object input, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("platform-calendar", input, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfCalendarEvent>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул событие календаря.");
    }

    public async Task<BelfCalendarEvent> RespondCalendarEventAsync(
        string eventId, string responseStatus, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync($"platform-calendar/{Uri.EscapeDataString(eventId)}/respond",
            new { response = responseStatus }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfCalendarEvent>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул событие календаря.");
    }

    public async Task<BelfCalendarEvent> UpdateCalendarEventAsync(
        string eventId, object input, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"platform-calendar/{Uri.EscapeDataString(eventId)}", input, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfCalendarEvent>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул событие календаря.");
    }

    public async Task<BelfCalendarEvent> CancelCalendarEventAsync(
        string eventId, int version, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Delete, $"platform-calendar/{Uri.EscapeDataString(eventId)}") {
            Content = JsonContent.Create(new { version }, options: _json),
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfCalendarEvent>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул событие календаря.");
    }

    public async Task<CorporateFile> UploadFileAsync(
        string filePath,
        string? folderId = null,
        CancellationToken cancellationToken = default,
        IProgress<long>? progress = null)
    {
        var info = new FileInfo(filePath);
        if (info.Length > 4 * 1024 * 1024)
            return await UploadFileResumableAsync(filePath, folderId, progress, cancellationToken);

        await using var stream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(stream);
        content.Add(fileContent, "file", Path.GetFileName(filePath));
        if (!string.IsNullOrWhiteSpace(folderId)) content.Add(new StringContent(folderId), "folderId");
        using var response = await _http.PostAsync("platform-files", content, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<FileResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул загруженный файл.");
        progress?.Report(info.Length);
        return MapFile(row);
    }

    private async Task<CorporateFile> UploadFileResumableAsync(
        string filePath, string? folderId, IProgress<long>? progress, CancellationToken cancellationToken)
    {
        var info = new FileInfo(filePath);
        string sha256;
        await using (var hashStream = File.OpenRead(filePath))
            sha256 = Convert.ToHexString(await SHA256.HashDataAsync(hashStream, cancellationToken)).ToLowerInvariant();

        using var createResponse = await _http.PostAsJsonAsync(
            "platform-files/upload-sessions",
            new { name = info.Name, totalBytes = info.Length.ToString(), folderId, sha256 },
            _json, cancellationToken);
        await EnsureSuccessAsync(createResponse, cancellationToken);
        var session = await createResponse.Content.ReadFromJsonAsync<UploadSessionResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не создал сессию загрузки.");

        const int chunkSize = 4 * 1024 * 1024;
        var buffer = new byte[chunkSize];
        await using var stream = new FileStream(
            filePath, FileMode.Open, FileAccess.Read, FileShare.Read, chunkSize,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        long offset = ParseSequence(session.ReceivedBytes);
        while (offset < info.Length)
        {
            var chunkOffset = offset;
            stream.Position = chunkOffset;
            var requested = (int)Math.Min(chunkSize, info.Length - offset);
            var read = await stream.ReadAsync(buffer.AsMemory(0, requested), cancellationToken);
            if (read <= 0) throw new EndOfStreamException("Файл завершился до заявленного размера.");

            Exception? lastError = null;
            for (var attempt = 1; attempt <= 3; attempt++)
            {
                try
                {
                    using var request = new HttpRequestMessage(HttpMethod.Put,
                        $"platform-files/upload-sessions/{Uri.EscapeDataString(session.Id)}/chunk");
                    request.Headers.Add("X-Upload-Offset", chunkOffset.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    request.Content = new ByteArrayContent(buffer, 0, read);
                    request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
                    using var response = await _http.SendAsync(request, cancellationToken);
                    await EnsureSuccessAsync(response, cancellationToken);
                    var state = await response.Content.ReadFromJsonAsync<UploadChunkResponse>(_json, cancellationToken)
                        ?? throw new InvalidOperationException("Сервер не подтвердил загруженный блок.");
                    offset = ParseSequence(state.ReceivedBytes);
                    progress?.Report(offset);
                    lastError = null;
                    break;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception error) when (attempt < 3)
                {
                    lastError = error;
                    await Task.Delay(TimeSpan.FromMilliseconds(250 * attempt), cancellationToken);
                    try
                    {
                        var state = await _http.GetFromJsonAsync<UploadSessionResponse>(
                            $"platform-files/upload-sessions/{Uri.EscapeDataString(session.Id)}", _json, cancellationToken);
                        offset = ParseSequence(state?.ReceivedBytes ?? chunkOffset.ToString());
                        if (offset == chunkOffset + read)
                        {
                            progress?.Report(offset);
                            lastError = null;
                            break;
                        }
                        if (offset != chunkOffset)
                            throw new InvalidOperationException("Сервер вернул недопустимое смещение загрузки.");
                    }
                    catch (OperationCanceledException) { throw; }
                    catch when (attempt < 3) { /* Retry the same idempotent chunk. */ }
                }
                catch (Exception error) { lastError = error; }
            }
            if (lastError is not null) throw lastError;
        }

        using var completeResponse = await _http.PostAsync(
            $"platform-files/upload-sessions/{Uri.EscapeDataString(session.Id)}/complete", null, cancellationToken);
        await EnsureSuccessAsync(completeResponse, cancellationToken);
        var row = await completeResponse.Content.ReadFromJsonAsync<FileResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не завершил загрузку файла.");
        return MapFile(row);
    }

    public async Task<IReadOnlyList<CorporateFile>> GetFilesAsync(
        string? folderId = null, bool deleted = false, CancellationToken cancellationToken = default)
    {
        var query = $"?deleted={deleted.ToString().ToLowerInvariant()}" +
            (string.IsNullOrWhiteSpace(folderId) ? "" : $"&folderId={Uri.EscapeDataString(folderId)}");
        var rows = await _http.GetFromJsonAsync<List<FileResponse>>("platform-files" + query, _json, cancellationToken)
            ?? new List<FileResponse>();
        return rows.Select(MapFile).ToList();
    }

    public async Task<CorporateFile> GetFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        var row = await _http.GetFromJsonAsync<FileResponse>(
            $"platform-files/{Uri.EscapeDataString(fileId)}", _json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул файл.");
        return MapFile(row);
    }

    public async Task<IReadOnlyList<CorporateFileFolder>> GetFileFoldersAsync(
        string? parentId = null, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<CorporateFileFolder>>(
            "platform-files/folders" + (string.IsNullOrWhiteSpace(parentId) ? "" : $"?parentId={Uri.EscapeDataString(parentId)}"),
            _json, cancellationToken) ?? [];

    public async Task<CorporateFileFolder> CreateFileFolderAsync(
        string name, string? parentId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("platform-files/folders", new { name, parentId }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<CorporateFileFolder>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул созданную папку.");
    }

    public async Task<CorporateFile> UpdateFileAsync(
        string fileId, string name, string? folderId, DateTimeOffset expectedUpdatedAt,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PatchAsJsonAsync($"platform-files/{Uri.EscapeDataString(fileId)}",
            new { name, folderId, expectedUpdatedAt }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<FileResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул изменённый файл.");
        return MapFile(row);
    }

    public async Task DeleteFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync($"platform-files/{Uri.EscapeDataString(fileId)}", cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<CorporateFile> RestoreFileAsync(string fileId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsync($"platform-files/{Uri.EscapeDataString(fileId)}/restore", null, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<FileResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул восстановленный файл.");
        return MapFile(row);
    }

    public async Task<IReadOnlyList<CorporateFileVersion>> GetFileVersionsAsync(
        string fileId, CancellationToken cancellationToken = default)
    {
        var rows = await _http.GetFromJsonAsync<List<FileVersionResponse>>(
            $"platform-files/{Uri.EscapeDataString(fileId)}/versions", _json, cancellationToken) ?? [];
        return rows.Select(row => new CorporateFileVersion(
            row.Id, row.Version, row.Name, row.MimeType, ParseSequence(row.SizeBytes), row.Sha256, row.CreatedAt)).ToList();
    }

    public async Task<CorporateFile> UploadFileVersionAsync(
        string fileId, int expectedVersion, string filePath, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(filePath);
        using var content = new MultipartFormDataContent();
        using var fileContent = new StreamContent(stream);
        content.Add(fileContent, "file", Path.GetFileName(filePath));
        content.Add(new StringContent(expectedVersion.ToString(System.Globalization.CultureInfo.InvariantCulture)), "expectedVersion");
        using var response = await _http.PostAsync(
            $"platform-files/{Uri.EscapeDataString(fileId)}/versions", content, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<FileResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул новую версию файла.");
        return MapFile(row);
    }

    public async Task DownloadFileVersionAsync(
        string fileId, int version, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"platform-files/{Uri.EscapeDataString(fileId)}/versions/{version}/content",
            HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(
            destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        await source.CopyToAsync(destination, cancellationToken);
    }

    public async Task DownloadFileAsync(
        string fileId, string destinationPath, CancellationToken cancellationToken = default)
    {
        using var response = await _http.GetAsync(
            $"platform-files/{Uri.EscapeDataString(fileId)}/content",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var destination = new FileStream(
            destinationPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
        await source.CopyToAsync(destination, cancellationToken);
    }

    public async Task<ChatReadState> MarkReadAsync(
        string channelId,
        long sequence,
        CancellationToken cancellationToken = default)
    {
        var path = $"messaging/channels/{Uri.EscapeDataString(channelId)}/read";
        using var response = await _http.PutAsJsonAsync(path, new { sequence }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        var row = await response.Content.ReadFromJsonAsync<ReadStateResponse>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул состояние прочтения.");
        return new ChatReadState(ParseSequence(row.LastReadSequence), ParseSequence(row.UnreadCount));
    }

    public async Task<IReadOnlyList<BelfProject>> GetProjectsAsync(CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProject>>("platform-workspace/projects", _json, cancellationToken)
        ?? new List<BelfProject>();

    public async Task<BelfProject> CreateProjectAsync(
        string key, string name, string? description, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync("platform-workspace/projects",
            new { key, name, description }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProject>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул созданный проект.");
    }

    public async Task<IReadOnlyList<BelfEmployeeDirectoryEntry>> GetEmployeeDirectoryAsync(
        CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfEmployeeDirectoryEntry>>(
            "platform-workspace/employees", _json, cancellationToken)
        ?? new List<BelfEmployeeDirectoryEntry>();

    public async Task SetProjectMemberAsync(
        string projectId, string employeeId, string role, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/members",
            new { employeeId, role }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<BelfProjectTask>> GetProjectTasksAsync(
        string projectId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProjectTask>>(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/tasks", _json, cancellationToken)
        ?? new List<BelfProjectTask>();

    public async Task<IReadOnlyList<BelfProjectMember>> GetProjectMembersAsync(
        string projectId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProjectMember>>(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/members", _json, cancellationToken)
        ?? new List<BelfProjectMember>();

    public async Task<BelfProjectTask> CreateProjectTaskAsync(
        string projectId, string title, string priority, string? description = null,
        DateTimeOffset? dueAt = null, string? assigneeId = null,
        string? parentTaskId = null, string? sprintId = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/tasks",
            new { title, priority, description, dueAt, assigneeId, parentTaskId, sprintId }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectTask>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул созданную задачу.");
    }

    public async Task<BelfProjectTask> UpdateProjectTaskAsync(
        string taskId, int version, string? status = null, string? priority = null,
        string? title = null, string? description = null, string? assigneeId = null,
        DateTimeOffset? dueAt = null, bool clearAssignee = false, bool clearDueAt = false,
        bool clearDescription = false, string? parentTaskId = null, string? sprintId = null,
        bool clearParentTask = false, bool clearSprint = false,
        CancellationToken cancellationToken = default)
    {
        var payload = new Dictionary<string, object?> { ["version"] = version };
        if (status is not null) payload["status"] = status;
        if (priority is not null) payload["priority"] = priority;
        if (title is not null) payload["title"] = title;
        if (description is not null || clearDescription) payload["description"] = description;
        if (assigneeId is not null || clearAssignee) payload["assigneeId"] = assigneeId;
        if (dueAt is not null || clearDueAt) payload["dueAt"] = dueAt;
        if (parentTaskId is not null || clearParentTask) payload["parentTaskId"] = parentTaskId;
        if (sprintId is not null || clearSprint) payload["sprintId"] = sprintId;
        using var request = new HttpRequestMessage(HttpMethod.Patch,
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}")
        {
            Content = JsonContent.Create(payload, options: _json),
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectTask>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул обновлённую задачу.");
    }

    public async Task<IReadOnlyList<BelfTaskComment>> GetTaskCommentsAsync(
        string taskId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfTaskComment>>(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/comments", _json, cancellationToken)
        ?? new List<BelfTaskComment>();

    public async Task<BelfTaskComment> AddTaskCommentAsync(
        string taskId, string body, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/comments",
            new { body }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfTaskComment>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул комментарий.");
    }

    public async Task<IReadOnlyList<BelfTaskAuditEvent>> GetTaskAuditAsync(
        string taskId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfTaskAuditEvent>>(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/audit", _json, cancellationToken)
        ?? new List<BelfTaskAuditEvent>();

    public async Task AttachFileToTaskAsync(
        string taskId, string fileId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/attachments",
            new { fileId }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task RemoveTaskAttachmentAsync(
        string taskId, string fileId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/attachments/{Uri.EscapeDataString(fileId)}",
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<BelfProjectLabel>> GetProjectLabelsAsync(
        string projectId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProjectLabel>>(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/labels", _json, cancellationToken)
        ?? new List<BelfProjectLabel>();

    public async Task<BelfProjectLabel> CreateProjectLabelAsync(
        string projectId, string name, string color, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/labels",
            new { name, color }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectLabel>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул метку.");
    }

    public async Task SetTaskLabelsAsync(
        string taskId, IReadOnlyCollection<string> labelIds, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/labels",
            new { labelIds }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task SetTaskWatchingAsync(
        string taskId, bool watching, CancellationToken cancellationToken = default)
    {
        var path = $"platform-workspace/tasks/{Uri.EscapeDataString(taskId)}/watch";
        using var response = watching
            ? await _http.PutAsJsonAsync(path, new { }, _json, cancellationToken)
            : await _http.DeleteAsync(path, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<BelfProjectSprint>> GetProjectSprintsAsync(
        string projectId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProjectSprint>>(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/sprints", _json, cancellationToken)
        ?? new List<BelfProjectSprint>();

    public async Task<BelfProjectSprint> CreateProjectSprintAsync(
        string projectId, string name, string? goal, string status,
        DateTimeOffset? startsAt, DateTimeOffset? endsAt, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/sprints",
            new { name, goal, status, startsAt, endsAt }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectSprint>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул спринт.");
    }

    public async Task<BelfProjectSprint> UpdateProjectSprintStatusAsync(
        string projectId, string sprintId, string status, CancellationToken cancellationToken = default)
    {
        using var request = new HttpRequestMessage(HttpMethod.Patch,
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/sprints/{Uri.EscapeDataString(sprintId)}")
        {
            Content = JsonContent.Create(new { status }, options: _json),
        };
        using var response = await _http.SendAsync(request, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectSprint>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул спринт.");
    }

    public async Task ReorderProjectTasksAsync(
        string projectId, string status, IReadOnlyCollection<string> taskIds,
        CancellationToken cancellationToken = default)
    {
        using var response = await _http.PutAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/tasks/reorder",
            new { status, taskIds }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    public async Task<IReadOnlyList<BelfProjectSavedView>> GetProjectViewsAsync(
        string projectId, CancellationToken cancellationToken = default) =>
        await _http.GetFromJsonAsync<List<BelfProjectSavedView>>(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/views", _json, cancellationToken)
        ?? new List<BelfProjectSavedView>();

    public async Task<BelfProjectSavedView> CreateProjectViewAsync(
        string projectId, string name, JsonElement filters, CancellationToken cancellationToken = default)
    {
        using var response = await _http.PostAsJsonAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/views",
            new { name, filters }, _json, cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
        return await response.Content.ReadFromJsonAsync<BelfProjectSavedView>(_json, cancellationToken)
            ?? throw new InvalidOperationException("Сервер не вернул представление.");
    }

    public async Task DeleteProjectViewAsync(
        string projectId, string viewId, CancellationToken cancellationToken = default)
    {
        using var response = await _http.DeleteAsync(
            $"platform-workspace/projects/{Uri.EscapeDataString(projectId)}/views/{Uri.EscapeDataString(viewId)}",
            cancellationToken);
        await EnsureSuccessAsync(response, cancellationToken);
    }

    private static long ParseSequence(string value) =>
        long.TryParse(value, out var parsed) ? parsed : 0;

    private static IReadOnlyList<ChatAttachment> MapAttachments(IReadOnlyList<AttachmentResponse>? rows) =>
        (rows ?? Array.Empty<AttachmentResponse>())
            .Select(row => new ChatAttachment(
                row.FileId, row.FileName, row.MimeType, ParseSequence(row.SizeBytes)))
            .ToList();

    private static async Task EnsureSuccessAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessStatusCode) return;
        var raw = await response.Content.ReadAsStringAsync(cancellationToken);
        try
        {
            var error = JsonSerializer.Deserialize<ErrorResponse>(raw, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            throw new InvalidOperationException(error?.Message ?? $"Ошибка сервера: {(int)response.StatusCode}.");
        }
        catch (JsonException)
        {
            throw new InvalidOperationException($"Ошибка сервера: {(int)response.StatusCode}.");
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed record LoginResponse(
        string Token, EmployeeResponse Employee, OrganizationResponse Organization, DeviceResponse Device,
        IReadOnlyList<string>? Modules, LicenseLease LicenseLease);
    private sealed record EmployeeResponse(string Id, string Email, string DisplayName, string Role);
    private sealed record OrganizationResponse(string Id, string Name, string Slug);
    private sealed record DeviceResponse(string Ownership, string Status);
    private sealed record ChannelResponse(
        string Id, string Name, string Type, int MemberCount, string LastSequence,
        string LastReadSequence, string UnreadCount);
    private sealed record DirectChannelResponse(string Id, string Name, string Type);
    private sealed record ReadStateResponse(string LastReadSequence, string UnreadCount);
    private sealed record MessageResponse(
        string Id, string ChannelId, string AuthorId, string Sequence, string Body,
        string? ReplyToId, DateTimeOffset CreatedAt, MessageAuthorResponse Author,
        IReadOnlyList<AttachmentResponse>? Attachments, DateTimeOffset? EditedAt, DateTimeOffset? DeletedAt,
        int Version, IReadOnlyList<string>? MentionIds);
    private sealed record AttachmentResponse(string FileId, string FileName, string MimeType, string SizeBytes);
    private sealed record FileResponse(
        string Id, string Name, string MimeType, string SizeBytes, string Sha256, string? FolderId,
        int VersionNumber, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, DateTimeOffset? DeletedAt);
    private sealed record FileVersionResponse(
        string Id, int Version, string Name, string MimeType, string SizeBytes, string Sha256, DateTimeOffset CreatedAt);
    private sealed record UploadSessionResponse(string Id, string ReceivedBytes, string Status);
    private sealed record UploadChunkResponse(string ReceivedBytes);
    private sealed record MessageAuthorResponse(string DisplayName);
    private sealed record ErrorResponse(string Message);

    private static CorporateFile MapFile(FileResponse row) => new(
        row.Id, row.Name, row.MimeType, ParseSequence(row.SizeBytes), row.Sha256,
        row.FolderId, row.VersionNumber, row.CreatedAt, row.UpdatedAt, row.DeletedAt);
    private static ChatMessage MapMessage(MessageResponse row) => new(
        row.Id, row.ChannelId, row.AuthorId, row.Author.DisplayName, ParseSequence(row.Sequence), row.Body,
        row.ReplyToId, row.CreatedAt, MapAttachments(row.Attachments), row.EditedAt, row.DeletedAt,
        row.Version, row.MentionIds);
}
