using System.Text.Json;
using System.IO;
using System.Net.Http;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Messaging;

public sealed class MessagingModuleService : IClientModuleService, IClientModuleEventSource, IAsyncDisposable
{
    private static readonly string[] AllowedCommands =
        ["messaging.channels", "messaging.messages", "messaging.message", "messaging.messagesAfter", "messaging.send", "messaging.read",
         "messaging.directory", "messaging.openDirect", "messaging.edit", "messaging.delete"];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;
    private readonly string _serverUrl;
    private readonly string _clientId;
    private readonly string _encryptionKey;
    private readonly SemaphoreSlim _flushLock = new(1, 1);
    private PlatformRealtimeClient? _realtime;
    private PlatformOfflineQueue? _offlineQueue;

    public MessagingModuleService(BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json,
        string serverUrl, string clientId, string encryptionKey)
    {
        _api = api; _session = session; _json = json; _serverUrl = serverUrl;
        _clientId = clientId; _encryptionKey = encryptionKey;
    }

    public event EventHandler<ClientModuleEvent>? EventRaised;

    public ClientModuleDescriptor Descriptor { get; } =
        new("messaging", "Сообщения", "message-square", "/messaging", true);
    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        EnsureSession();
        EnsureRuntime();
        return command switch
        {
            "messaging.channels" => await ChannelsAsync(cancellationToken),
            "messaging.messages" => await MessagesAsync(payload, cancellationToken),
            "messaging.message" => await MessageAsync(payload, cancellationToken),
            "messaging.messagesAfter" => await MessagesAfterAsync(payload, cancellationToken),
            "messaging.send" => await SendAsync(payload, cancellationToken),
            "messaging.read" => await ReadAsync(payload, cancellationToken),
            "messaging.directory" => await _api.GetMessagingDirectoryAsync(cancellationToken),
            "messaging.openDirect" => await OpenDirectAsync(payload, cancellationToken),
            "messaging.edit" => await EditAsync(payload, cancellationToken),
            "messaging.delete" => await DeleteAsync(payload, cancellationToken),
            _ => throw new InvalidOperationException("Команда Messaging не разрешена"),
        };
    }

    private async Task<object> ChannelsAsync(CancellationToken cancellationToken)
    {
        var channels = await _api.GetChannelsAsync(cancellationToken);
        foreach (var channel in channels) await _realtime!.SubscribeAsync(channel.Id);
        return channels;
    }

    private async Task<object> MessagesAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ChannelInput>(_json) ?? throw new InvalidOperationException("Канал не указан");
        return await _api.GetMessagesAsync(input.ChannelId, cancellationToken);
    }

    private async Task<object> MessagesAfterAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CursorInput>(_json) ?? throw new InvalidOperationException("Канал не указан");
        return await _api.GetMessagesAfterAsync(input.ChannelId, input.Sequence, cancellationToken);
    }

    private async Task<object> MessageAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<MessageInput>(_json) ?? throw new InvalidOperationException("Сообщение не указано");
        return await _api.GetMessageAsync(input.MessageId, cancellationToken);
    }

    private async Task<object> SendAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<SendInput>(_json) ?? throw new InvalidOperationException("Сообщение не указано");
        if (string.IsNullOrWhiteSpace(input.Body)) throw new InvalidOperationException("Сообщение пустое");
        var pending = new PendingChatMessage(input.ClientMessageId, input.ChannelId, input.Body.Trim(),
            DateTimeOffset.UtcNow, input.AttachmentIds?.ToArray() ?? [], input.MentionIds?.ToArray() ?? []);
        try
        {
            var message = await _api.SendMessageAsync(pending.ChannelId, pending.Body,
                pending.ClientMessageId, pending.AttachmentIds, pending.MentionIds, cancellationToken);
            return new { queued = false, message };
        }
        catch (Exception error) when (IsTransient(error))
        {
            _offlineQueue!.Enqueue(pending);
            EventRaised?.Invoke(this, new("messaging", "queue.changed", new { queued = true }));
            return new { queued = true, message = (ChatMessage?)null };
        }
    }

    private async Task<object> ReadAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ReadInput>(_json) ?? throw new InvalidOperationException("Канал не указан");
        return await _api.MarkReadAsync(input.ChannelId, input.Sequence, cancellationToken);
    }

    private void EnsureSession() { if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF"); }

    private void EnsureRuntime()
    {
        if (_realtime is not null) return;
        var session = _session()!;
        _offlineQueue = new PlatformOfflineQueue(_clientId, _encryptionKey);
        _realtime = new PlatformRealtimeClient(_serverUrl, session.Token);
        _realtime.ChannelChanged += OnChannelChanged;
        _realtime.StatusChanged += OnStatusChanged;
        _realtime.Start();
    }

    private void OnChannelChanged(object? sender, PlatformChannelEvent value) =>
        EventRaised?.Invoke(this, new("messaging", "channel.changed", value));

    private void OnStatusChanged(object? sender, string status)
    {
        EventRaised?.Invoke(this, new("messaging", "connection.changed", new { status }));
        if (status == "live") _ = FlushOfflineQueueAsync();
    }

    private async Task FlushOfflineQueueAsync()
    {
        if (_offlineQueue is null || !await _flushLock.WaitAsync(0)) return;
        try
        {
            while (true)
            {
                var pending = _offlineQueue.Load(100);
                if (pending.Count == 0) break;
                foreach (var message in pending)
                {
                    await _api.SendMessageAsync(message.ChannelId, message.Body,
                        message.ClientMessageId, message.AttachmentIds, message.MentionIds);
                    _offlineQueue.Remove(message.ClientMessageId);
                }
                if (pending.Count < 100) break;
            }
            EventRaised?.Invoke(this, new("messaging", "queue.flushed", null));
        }
        catch (Exception error) when (IsTransient(error)) { }
        catch (Exception error)
        {
            EventRaised?.Invoke(this, new("messaging", "queue.failed", new { error = error.Message }));
        }
        finally { _flushLock.Release(); }
    }

    private static bool IsTransient(Exception error) =>
        error is HttpRequestException or TaskCanceledException or IOException;

    public async ValueTask DisposeAsync()
    {
        if (_realtime is not null)
        {
            _realtime.ChannelChanged -= OnChannelChanged;
            _realtime.StatusChanged -= OnStatusChanged;
            await _realtime.DisposeAsync();
        }
        _flushLock.Dispose();
    }
    private sealed record ChannelInput(string ChannelId);
    private sealed record MessageInput(string MessageId);
    private sealed record CursorInput(string ChannelId, long Sequence);
    private sealed record ReadInput(string ChannelId, long Sequence);
    private sealed record SendInput(string ChannelId, string Body, Guid ClientMessageId, IReadOnlyCollection<string>? AttachmentIds, IReadOnlyCollection<string>? MentionIds);
    private sealed record DirectInput(string EmployeeId);
    private sealed record MutationInput(string MessageId, string Body, int Version, IReadOnlyCollection<string>? MentionIds);
    private sealed record DeleteInput(string MessageId, int Version);

    private async Task<object> OpenDirectAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<DirectInput>(_json) ?? throw new InvalidOperationException("Сотрудник не указан");
        return await _api.OpenDirectChannelAsync(input.EmployeeId, cancellationToken);
    }

    private async Task<object> EditAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<MutationInput>(_json) ?? throw new InvalidOperationException("Сообщение не указано");
        return await _api.EditMessageAsync(input.MessageId, input.Body.Trim(), input.Version, input.MentionIds, cancellationToken);
    }

    private async Task<object> DeleteAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<DeleteInput>(_json) ?? throw new InvalidOperationException("Сообщение не указано");
        return await _api.DeleteMessageAsync(input.MessageId, input.Version, cancellationToken);
    }
}
