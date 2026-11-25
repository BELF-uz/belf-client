using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Net.Http;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;
using BelfProctor.Models;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;
using WpfButton = System.Windows.Controls.Button;
using WpfListBox = System.Windows.Controls.ListBox;
using WpfTextBox = System.Windows.Controls.TextBox;
using WpfBrushes = System.Windows.Media.Brushes;
using WpfColor = System.Windows.Media.Color;
using WpfHorizontalAlignment = System.Windows.HorizontalAlignment;

namespace BelfProctor.UI;

public static class DesktopShell
{
    public static void Run(ProctorSettings settings)
    {
        var application = new System.Windows.Application
        {
            ShutdownMode = ShutdownMode.OnMainWindowClose,
        };
        application.Run(new BelfDesktopWindow(settings));
    }
}

internal sealed class BelfDesktopWindow : Window
{
    private readonly ProctorSettings _settings;
    private readonly BelfPlatformApi _api;
    private readonly Grid _content = new();
    private readonly TextBlock _status = new() { Foreground = WpfBrushes.Firebrick };
    private EmployeeSession? _session;
    private PlatformRealtimeClient? _realtime;
    private PlatformOfflineQueue? _offlineQueue;

    public BelfDesktopWindow(ProctorSettings settings)
    {
        _settings = settings;
        _api = new BelfPlatformApi(settings.ServerUrl);
        Title = "BELF";
        Width = 1180;
        Height = 760;
        MinWidth = 920;
        MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        Background = new SolidColorBrush(WpfColor.FromRgb(245, 247, 249));
        Closed += async (_, _) =>
        {
            if (_realtime is not null) await _realtime.DisposeAsync();
            _api.Dispose();
        };
        ShowLogin();
    }

    private void ShowLogin()
    {
        var organization = Field("Организация");
        var email = Field("Рабочая почта");
        var password = new PasswordBox { Margin = new Thickness(0, 6, 0, 16), Height = 38 };
        var button = new WpfButton { Content = "Войти в BELF", Height = 42 };
        var panel = new StackPanel { Width = 380, VerticalAlignment = VerticalAlignment.Center };
        panel.Children.Add(new TextBlock { Text = "BELF", FontSize = 36, FontWeight = FontWeights.Bold });
        panel.Children.Add(new TextBlock { Text = "Корпоративная цифровая платформа", Margin = new Thickness(0, 4, 0, 24) });
        panel.Children.Add(new TextBlock { Text = "Организация" });
        panel.Children.Add(organization);
        panel.Children.Add(new TextBlock { Text = "Рабочая почта" });
        panel.Children.Add(email);
        panel.Children.Add(new TextBlock { Text = "Пароль" });
        panel.Children.Add(password);
        panel.Children.Add(button);
        panel.Children.Add(_status);
        Content = new Grid { Children = { panel } };

        button.Click += async (_, _) =>
        {
            button.IsEnabled = false;
            _status.Text = "Выполняется вход…";
            try
            {
                _session = await _api.LoginAsync(
                    organization.Text.Trim(), email.Text.Trim(), password.Password, _settings.ClientId);
                _offlineQueue = new PlatformOfflineQueue(_settings.ClientId, _settings.EncryptionKey);
                _realtime = new PlatformRealtimeClient(_settings.ServerUrl, _session.Token);
                _realtime.Start();
                await ShowWorkspaceAsync();
            }
            catch (Exception ex) { _status.Text = ex.Message; }
            finally { button.IsEnabled = true; }
        };
    }

    private async Task ShowWorkspaceAsync()
    {
        var shell = new Grid();
        shell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(230) });
        shell.ColumnDefinitions.Add(new ColumnDefinition());
        var navigation = new StackPanel { Background = new SolidColorBrush(WpfColor.FromRgb(20, 35, 28)) };
        navigation.Children.Add(new TextBlock
        {
            Text = "BELF", Foreground = WpfBrushes.White, FontSize = 28,
            FontWeight = FontWeights.Bold, Margin = new Thickness(24),
        });
        navigation.Children.Add(NavigationButton("Обзор", false));
        navigation.Children.Add(NavigationButton("Сообщения", true));
        navigation.Children.Add(NavigationButton("Проекты", false));
        navigation.Children.Add(NavigationButton("Файлы", false));
        Grid.SetColumn(navigation, 0);
        Grid.SetColumn(_content, 1);
        shell.Children.Add(navigation);
        shell.Children.Add(_content);
        Content = shell;
        await ShowChatAsync();
    }

    private async Task ShowChatAsync()
    {
        _content.Children.Clear();
        _content.Children.Add(new TextBlock { Text = "Загрузка каналов…", Margin = new Thickness(32) });
        try
        {
            var channels = await _api.GetChannelsAsync();
            _content.Children.Clear();
            _content.Children.Add(new ChatPanel(_api, _realtime!, _offlineQueue!, channels));
        }
        catch (Exception ex)
        {
            _content.Children.Clear();
            _content.Children.Add(new TextBlock { Text = ex.Message, Margin = new Thickness(32), Foreground = WpfBrushes.Firebrick });
        }
    }

    private static WpfTextBox Field(string name) => new()
    {
        ToolTip = name, Margin = new Thickness(0, 6, 0, 16), Height = 38,
    };

    private static WpfButton NavigationButton(string title, bool enabled) => new()
    {
        Content = title, IsEnabled = enabled, Height = 44,
        Margin = new Thickness(12, 3, 12, 3), HorizontalContentAlignment = WpfHorizontalAlignment.Left,
    };
}

internal sealed class ChatPanel : Grid
{
    private readonly BelfPlatformApi _api;
    private readonly PlatformRealtimeClient _realtime;
    private readonly PlatformOfflineQueue _offlineQueue;
    private readonly WpfListBox _messages = new();
    private readonly WpfListBox _channelList;
    private readonly WpfTextBox _composer = new() { MinHeight = 42, AcceptsReturn = true };
    private readonly TextBlock _connectionStatus = new() { Margin = new Thickness(0, 0, 0, 8) };
    private readonly List<ChatMessage> _loadedMessages = new();
    private readonly HashSet<string> _loadedMessageIds = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ChatChannel> _channels;
    private readonly SemaphoreSlim _syncLock = new(1, 1);
    private readonly List<CorporateFile> _pendingAttachments = new();
    private ChatChannel? _channel;

    public ChatPanel(
        BelfPlatformApi api,
        PlatformRealtimeClient realtime,
        PlatformOfflineQueue offlineQueue,
        IReadOnlyList<ChatChannel> channels)
    {
        _api = api;
        _realtime = realtime;
        _offlineQueue = offlineQueue;
        _channels = channels.ToDictionary(channel => channel.Id, StringComparer.Ordinal);
        _channelList = new WpfListBox
        {
            ItemsSource = channels,
            DisplayMemberPath = nameof(ChatChannel.DisplayName),
            Margin = new Thickness(12),
        };
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        ColumnDefinitions.Add(new ColumnDefinition());
        var right = new Grid { Margin = new Thickness(16) };
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        right.RowDefinitions.Add(new RowDefinition());
        right.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var send = new WpfButton { Content = "Отправить", Width = 110, Margin = new Thickness(8, 0, 0, 0) };
        var attach = new WpfButton { Content = "Файл", Width = 80, Margin = new Thickness(8, 0, 0, 0) };
        var composerRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
        DockPanel.SetDock(send, Dock.Right);
        DockPanel.SetDock(attach, Dock.Right);
        composerRow.Children.Add(send);
        composerRow.Children.Add(attach);
        composerRow.Children.Add(_composer);
        Grid.SetRow(_connectionStatus, 0);
        Grid.SetRow(_messages, 1);
        Grid.SetRow(composerRow, 2);
        right.Children.Add(_connectionStatus);
        right.Children.Add(_messages);
        right.Children.Add(composerRow);
        Grid.SetColumn(_channelList, 0);
        Grid.SetColumn(right, 1);
        Children.Add(_channelList);
        Children.Add(right);

        _channelList.SelectionChanged += async (_, _) =>
        {
            _channel = _channelList.SelectedItem as ChatChannel;
            if (_channel is not null) await LoadLatestAsync();
        };
        _realtime.ChannelChanged += OnChannelChanged;
        _realtime.StatusChanged += OnStatusChanged;
        Unloaded += (_, _) =>
        {
            _realtime.ChannelChanged -= OnChannelChanged;
            _realtime.StatusChanged -= OnStatusChanged;
        };
        send.Click += async (_, _) =>
        {
            if (_channel is null || string.IsNullOrWhiteSpace(_composer.Text)) return;
            var pending = new PendingChatMessage(
                Guid.NewGuid(), _channel.Id, _composer.Text.Trim(), DateTimeOffset.UtcNow,
                _pendingAttachments.Select(file => file.Id).ToArray());
            send.IsEnabled = false;
            try
            {
                await _api.SendMessageAsync(
                    pending.ChannelId, pending.Body, pending.ClientMessageId, pending.AttachmentIds);
            }
            catch (Exception ex) when (IsTransient(ex))
            {
                _offlineQueue.Enqueue(pending);
                _connectionStatus.Text = "Сообщение сохранено локально и будет отправлено после восстановления связи.";
            }
            catch (Exception ex)
            {
                _connectionStatus.Text = ex.Message;
                return;
            }
            finally { send.IsEnabled = true; }
            _composer.Clear();
            _pendingAttachments.Clear();
            await RecoverMissedAsync();
        };
        attach.Click += async (_, _) =>
        {
            var picker = new WpfOpenFileDialog { Multiselect = true, Title = "Добавить файлы в сообщение" };
            if (picker.ShowDialog() != true) return;
            attach.IsEnabled = false;
            try
            {
                foreach (var fileName in picker.FileNames.Take(10 - _pendingAttachments.Count))
                    _pendingAttachments.Add(await _api.UploadFileAsync(fileName, cancellationToken: default));
                _connectionStatus.Text = $"Прикреплено файлов: {_pendingAttachments.Count}";
            }
            catch (Exception ex) { _connectionStatus.Text = $"Не удалось загрузить файл: {ex.Message}"; }
            finally { attach.IsEnabled = true; }
        };
        _ = SubscribeToChannelsAsync(channels);
        if (channels.Count > 0) _channelList.SelectedIndex = 0;
    }

    private async Task SubscribeToChannelsAsync(IEnumerable<ChatChannel> channels)
    {
        foreach (var channel in channels) await _realtime.SubscribeAsync(channel.Id);
    }

    private void OnChannelChanged(object? sender, PlatformChannelEvent channelEvent)
    {
        Dispatcher.InvokeAsync(async () =>
        {
            if (channelEvent.Type == "read.updated")
            {
                await RefreshChannelStatesAsync();
                return;
            }
            if (_channel?.Id == channelEvent.ChannelId)
            {
                await RecoverMissedAsync();
                return;
            }
            if (_channels.TryGetValue(channelEvent.ChannelId, out var channel))
            {
                channel.ApplyRemoteSequence(channelEvent.Sequence);
                _channelList.Items.Refresh();
            }
        });
    }

    private void OnStatusChanged(object? sender, string status)
    {
        Dispatcher.InvokeAsync(async () =>
        {
            _connectionStatus.Text = status switch
            {
                "live" => "Связь установлена",
                "offline" => "Нет связи — сообщения будут сохранены на устройстве",
                "reconnecting" => "Восстановление связи…",
                _ => "Подключение…",
            };
            if (status != "live") return;
            await FlushOfflineQueueAsync();
            await RefreshChannelStatesAsync();
            await RecoverMissedAsync();
        });
    }

    private async Task LoadLatestAsync()
    {
        if (_channel is null) return;
        var channelId = _channel.Id;
        var rows = await _api.GetMessagesAsync(channelId);
        if (_channel?.Id != channelId) return;
        _loadedMessages.Clear();
        _loadedMessageIds.Clear();
        AppendMessages(rows);
        await MarkVisibleMessagesReadAsync();
    }

    private async Task RecoverMissedAsync()
    {
        if (_channel is null || !await _syncLock.WaitAsync(0)) return;
        try
        {
            var channelId = _channel.Id;
            var cursor = _loadedMessages.Count == 0 ? 0 : _loadedMessages.Max(row => row.Sequence);
            while (_channel?.Id == channelId)
            {
                var rows = await _api.GetMessagesAfterAsync(channelId, cursor);
                if (_channel?.Id != channelId) return;
                AppendMessages(rows);
                if (rows.Count == 0)
                {
                    await MarkVisibleMessagesReadAsync();
                    return;
                }
                var nextCursor = rows.Max(row => row.Sequence);
                if (nextCursor <= cursor) return;
                cursor = nextCursor;
                if (rows.Count < 500)
                {
                    await MarkVisibleMessagesReadAsync();
                    return;
                }
            }
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            _connectionStatus.Text = "Диапазон сообщений будет восстановлен после подключения.";
        }
        finally { _syncLock.Release(); }
    }

    private async Task FlushOfflineQueueAsync()
    {
        if (!await _syncLock.WaitAsync(0)) return;
        try
        {
            while (true)
            {
                var pending = _offlineQueue.Load(100);
                if (pending.Count == 0) return;
                foreach (var message in pending)
                {
                    await _api.SendMessageAsync(
                        message.ChannelId, message.Body, message.ClientMessageId, message.AttachmentIds);
                    _offlineQueue.Remove(message.ClientMessageId);
                }
                if (pending.Count < 100) return;
            }
        }
        catch (Exception ex) when (IsTransient(ex))
        {
            _connectionStatus.Text = "Очередь сохранена; повторная отправка продолжится после подключения.";
        }
        catch (Exception ex)
        {
            _connectionStatus.Text = $"Не удалось отправить локальную очередь: {ex.Message}";
        }
        finally { _syncLock.Release(); }
    }

    private void AppendMessages(IEnumerable<ChatMessage> rows)
    {
        foreach (var row in rows.OrderBy(row => row.Sequence))
        {
            if (_loadedMessageIds.Add(row.Id)) _loadedMessages.Add(row);
        }
        _loadedMessages.Sort((left, right) => left.Sequence.CompareTo(right.Sequence));
        _messages.ItemsSource = _loadedMessages
            .Select(row => $"{row.AuthorName}  {row.CreatedAt.LocalDateTime:g}\n{row.Body}{FormatAttachments(row.Attachments)}")
            .ToList();
        if (_messages.Items.Count > 0) _messages.ScrollIntoView(_messages.Items[^1]);
    }

    private static string FormatAttachments(IReadOnlyList<ChatAttachment> attachments) =>
        attachments.Count == 0
            ? string.Empty
            : "\n📎 " + string.Join(", ", attachments.Select(file => file.FileName));

    private async Task MarkVisibleMessagesReadAsync()
    {
        if (_channel is null || _loadedMessages.Count == 0) return;
        var channel = _channel;
        var latestSequence = _loadedMessages.Max(row => row.Sequence);
        if (latestSequence <= channel.LastReadSequence) return;
        var readState = await _api.MarkReadAsync(channel.Id, latestSequence);
        if (_channel?.Id != channel.Id) return;
        channel.ApplyReadState(latestSequence, readState.LastReadSequence, readState.UnreadCount);
        _channelList.Items.Refresh();
    }

    private async Task RefreshChannelStatesAsync()
    {
        try
        {
            var latest = await _api.GetChannelsAsync();
            foreach (var serverChannel in latest)
            {
                if (_channels.TryGetValue(serverChannel.Id, out var channel))
                    channel.ApplyServerState(serverChannel);
            }
            _channelList.Items.Refresh();
        }
        catch (Exception ex) when (IsTransient(ex)) { }
    }

    private static bool IsTransient(Exception exception) =>
        exception is HttpRequestException or TaskCanceledException;
}
