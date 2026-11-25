using System.Text.Json;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Notifications;

public sealed class NotificationsModuleService : IClientModuleService, IClientModuleEventSource, IAsyncDisposable
{
    private static readonly string[] AllowedCommands =
        ["notifications.list", "notifications.unreadCount", "notifications.read", "notifications.readAll",
         "notifications.preferences", "notifications.savePreferences"];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;
    private readonly string _serverUrl;
    private PlatformRealtimeClient? _realtime;
    private readonly System.Windows.Forms.NotifyIcon _notifyIcon = new()
    {
        Icon = System.Drawing.SystemIcons.Information,
        Text = "BELF",
        Visible = true,
    };

    public NotificationsModuleService(BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json, string serverUrl)
    {
        _api = api; _session = session; _json = json; _serverUrl = serverUrl;
    }

    public ClientModuleDescriptor Descriptor { get; } =
        new("notifications", "Уведомления", "bell", "/notifications", true);
    public IReadOnlyCollection<string> Commands => AllowedCommands;
    public event EventHandler<ClientModuleEvent>? EventRaised;

    public async Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF");
        EnsureRealtime();
        return command switch
        {
            "notifications.list" => await ListAsync(payload, cancellationToken),
            "notifications.unreadCount" => await _api.GetNotificationCountAsync(cancellationToken),
            "notifications.read" => await _api.ReadNotificationAsync(RequiredId(payload), cancellationToken),
            "notifications.readAll" => await _api.ReadAllNotificationsAsync(cancellationToken),
            "notifications.preferences" => await _api.GetNotificationPreferencesAsync(cancellationToken),
            "notifications.savePreferences" => await SavePreferencesAsync(payload, cancellationToken),
            _ => throw new InvalidOperationException("Команда Notifications не разрешена"),
        };
    }

    private async Task<object?> ListAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ListInput>(_json) ?? new ListInput();
        return await _api.GetNotificationsAsync(input.Unread, input.Take, input.Cursor, cancellationToken);
    }

    private string RequiredId(JsonElement payload)
    {
        var input = payload.Deserialize<ReadInput>(_json);
        return string.IsNullOrWhiteSpace(input?.NotificationId)
            ? throw new InvalidOperationException("Уведомление не указано") : input.NotificationId;
    }

    private async Task<object?> SavePreferencesAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<PreferencesInput>(_json)
            ?? throw new InvalidOperationException("Настройки уведомлений не указаны");
        return await _api.SaveNotificationPreferencesAsync(input.Preferences, cancellationToken);
    }

    private void EnsureRealtime()
    {
        if (_realtime is not null) return;
        _realtime = new PlatformRealtimeClient(_serverUrl, _session()!.Token);
        _realtime.EmployeeChanged += OnEmployeeChanged;
        _realtime.Start();
    }

    private void OnEmployeeChanged(object? sender, PlatformEmployeeEvent value)
    {
        if (!value.Type.StartsWith("notification.", StringComparison.Ordinal)) return;
        EventRaised?.Invoke(this, new ClientModuleEvent("notifications", "changed", value.Payload));
        if (value.Type != "notification.created") return;
        try
        {
            var notification = value.Payload.Deserialize<BelfNotification>(_json);
            if (notification is null) return;
            var critical = notification.Kind is "FILE_SECURITY_ALERT" or "DEVICE_ACCESS_CHANGED" or "ADMIN_SECURITY_ALERT";
            _notifyIcon.ShowBalloonTip(
                5000, notification.Title, notification.Body,
                critical ? System.Windows.Forms.ToolTipIcon.Warning : System.Windows.Forms.ToolTipIcon.Info);
        }
        catch (Exception) { }
    }

    public async ValueTask DisposeAsync()
    {
        if (_realtime is not null)
        {
            _realtime.EmployeeChanged -= OnEmployeeChanged;
            await _realtime.DisposeAsync();
        }
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
    }

    private sealed record ListInput(bool Unread = false, int Take = 30, string? Cursor = null);
    private sealed record ReadInput(string NotificationId);
    private sealed record PreferencesInput(IReadOnlyList<BelfNotificationPreference> Preferences);
}
