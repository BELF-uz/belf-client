using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.IO;

namespace BelfProctor.Services.Platform;

public sealed record PlatformChannelEvent(string Type, string ChannelId, long Sequence);
public sealed record PlatformEmployeeEvent(string Type, JsonElement Payload);

public sealed class PlatformRealtimeClient : IAsyncDisposable
{
    private readonly Uri _baseUri;
    private readonly string _accessToken;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly HashSet<string> _channels = new(StringComparer.Ordinal);
    private readonly object _gate = new();
    private ClientWebSocket? _socket;
    private Task? _runTask;
    private int _frameId;

    public event EventHandler<PlatformChannelEvent>? ChannelChanged;
    public event EventHandler<PlatformEmployeeEvent>? EmployeeChanged;
    public event EventHandler<string>? StatusChanged;

    public PlatformRealtimeClient(string serverUrl, string token)
    {
        var root = serverUrl.TrimEnd('/');
        if (root.EndsWith("/api", StringComparison.OrdinalIgnoreCase)) root = root[..^4];
        var http = new Uri(root + "/");
        var builder = new UriBuilder(http)
        {
            Scheme = http.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) ? "wss" : "ws",
            Path = "/ws/platform",
            Query = "v=1",
        };
        _baseUri = builder.Uri;
        _accessToken = token;
    }

    public void Start() => _runTask ??= Task.Run(() => RunAsync(_lifetime.Token));

    public async Task SubscribeAsync(string channelId)
    {
        lock (_gate) _channels.Add(channelId);
        await SendSubscriptionAsync(new[] { channelId }, "subscribe", _lifetime.Token);
    }

    public async Task UnsubscribeAsync(string channelId)
    {
        lock (_gate) _channels.Remove(channelId);
        await SendSubscriptionAsync(new[] { channelId }, "unsubscribe", _lifetime.Token);
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        var attempt = 0;
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                StatusChanged?.Invoke(this, attempt == 0 ? "connecting" : "reconnecting");
                using var socket = new ClientWebSocket();
                socket.Options.SetRequestHeader("Authorization", $"Bearer {_accessToken}");
                _socket = socket;
                await socket.ConnectAsync(_baseUri, cancellationToken);
                attempt = 0;
                StatusChanged?.Invoke(this, "live");
                string[] channels;
                lock (_gate) channels = _channels.ToArray();
                if (channels.Length > 0) await SendSubscriptionAsync(channels, "subscribe", cancellationToken);

                using var heartbeat = new PeriodicTimer(TimeSpan.FromSeconds(25));
                var heartbeatTask = SendHeartbeatsAsync(socket, heartbeat, cancellationToken);
                await ReceiveAsync(socket, cancellationToken);
                await heartbeatTask;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { break; }
            catch
            {
                StatusChanged?.Invoke(this, "offline");
            }
            finally { _socket = null; }

            attempt++;
            var baseDelay = Math.Min(30_000, 1_000 * Math.Pow(2, Math.Min(attempt - 1, 5)));
            var jitter = 0.75 + Random.Shared.NextDouble() * 0.5;
            await Task.Delay(TimeSpan.FromMilliseconds(baseDelay * jitter), cancellationToken);
        }
    }

    private async Task ReceiveAsync(ClientWebSocket socket, CancellationToken cancellationToken)
    {
        var buffer = new byte[64 * 1024];
        while (socket.State == WebSocketState.Open && !cancellationToken.IsCancellationRequested)
        {
            using var stream = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, cancellationToken);
                if (result.MessageType == WebSocketMessageType.Close) return;
                stream.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            if (result.MessageType != WebSocketMessageType.Text) continue;
            HandleFrame(Encoding.UTF8.GetString(stream.ToArray()));
        }
    }

    private void HandleFrame(string raw)
    {
        try
        {
            using var document = JsonDocument.Parse(raw);
            var root = document.RootElement;
            if (!root.TryGetProperty("kind", out var kind) || kind.GetString() != "event") return;
            if (!root.TryGetProperty("event", out var eventNode)) return;
            var type = eventNode.TryGetProperty("type", out var typeNode)
                ? typeNode.GetString() ?? "unknown"
                : "unknown";
            var sequence = eventNode.TryGetProperty("sequence", out var sequenceNode)
                && long.TryParse(sequenceNode.GetString(), out var parsedSequence)
                ? parsedSequence
                : 0;
            if (eventNode.TryGetProperty("channelId", out var channel))
            {
                var channelId = channel.GetString();
                if (!string.IsNullOrWhiteSpace(channelId))
                    ChannelChanged?.Invoke(this, new PlatformChannelEvent(type, channelId, sequence));
            }
            else if (eventNode.TryGetProperty("payload", out var payload))
                EmployeeChanged?.Invoke(this, new PlatformEmployeeEvent(type, payload.Clone()));
        }
        catch (JsonException) { }
    }

    private async Task SendSubscriptionAsync(
        IReadOnlyCollection<string> channels,
        string kind,
        CancellationToken cancellationToken)
    {
        var socket = _socket;
        if (socket?.State != WebSocketState.Open || channels.Count == 0) return;
        var frame = JsonSerializer.Serialize(new { kind, id = Interlocked.Increment(ref _frameId), channels });
            await SendTextAsync(socket, frame, cancellationToken);
    }

    private async Task SendHeartbeatsAsync(
        ClientWebSocket socket,
        PeriodicTimer timer,
        CancellationToken cancellationToken)
    {
        while (await timer.WaitForNextTickAsync(cancellationToken))
        {
            if (socket.State != WebSocketState.Open) return;
            await SendTextAsync(socket, "{\"kind\":\"ping\"}", cancellationToken);
        }
    }

    private async Task SendTextAsync(ClientWebSocket socket, string value, CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        await _sendLock.WaitAsync(cancellationToken);
        try { await socket.SendAsync(bytes, WebSocketMessageType.Text, true, cancellationToken); }
        finally { _sendLock.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        _lifetime.Cancel();
        if (_socket?.State == WebSocketState.Open)
        {
            try { await _socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client closing", CancellationToken.None); }
            catch { }
        }
        if (_runTask is not null)
        {
            try { await _runTask; } catch (OperationCanceledException) { }
        }
        _lifetime.Dispose();
        _sendLock.Dispose();
    }
}
