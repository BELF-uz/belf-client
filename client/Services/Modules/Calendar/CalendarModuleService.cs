using System.Text.Json;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Calendar;

public sealed class CalendarModuleService : IClientModuleService
{
    private static readonly string[] AllowedCommands =
        ["calendar.list", "calendar.directory", "calendar.create", "calendar.update", "calendar.respond", "calendar.cancel"];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;

    public CalendarModuleService(BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json)
    { _api = api; _session = session; _json = json; }

    public ClientModuleDescriptor Descriptor { get; } = new("calendar", "Календарь", "calendar-days", "/calendar", true);
    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF");
        return command switch {
            "calendar.list" => await ListAsync(payload, cancellationToken),
            "calendar.directory" => await _api.GetMessagingDirectoryAsync(cancellationToken),
            "calendar.create" => await CreateAsync(payload, cancellationToken),
            "calendar.update" => await UpdateAsync(payload, cancellationToken),
            "calendar.respond" => await RespondAsync(payload, cancellationToken),
            "calendar.cancel" => await CancelAsync(payload, cancellationToken),
            _ => throw new InvalidOperationException("Команда Calendar не разрешена"),
        };
    }

    private async Task<object> ListAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<RangeInput>(_json) ?? throw new InvalidOperationException("Период не указан");
        return await _api.GetCalendarEventsAsync(input.From, input.To, cancellationToken);
    }
    private async Task<object> CreateAsync(JsonElement payload, CancellationToken cancellationToken) =>
        await _api.CreateCalendarEventAsync(payload, cancellationToken);
    private async Task<object> UpdateAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        if (!payload.TryGetProperty("eventId", out var eventId) || string.IsNullOrWhiteSpace(eventId.GetString()))
            throw new InvalidOperationException("Событие не указано");
        return await _api.UpdateCalendarEventAsync(eventId.GetString()!, payload, cancellationToken);
    }
    private async Task<object> RespondAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ResponseInput>(_json) ?? throw new InvalidOperationException("Ответ не указан");
        return await _api.RespondCalendarEventAsync(input.EventId, input.Response, cancellationToken);
    }
    private async Task<object> CancelAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CancelInput>(_json) ?? throw new InvalidOperationException("Событие не указано");
        return await _api.CancelCalendarEventAsync(input.EventId, input.Version, cancellationToken);
    }
    private sealed record RangeInput(DateTimeOffset From, DateTimeOffset To);
    private sealed record ResponseInput(string EventId, string Response);
    private sealed record CancelInput(string EventId, int Version);
}
