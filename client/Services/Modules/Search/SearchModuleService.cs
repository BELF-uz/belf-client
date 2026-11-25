using System.Text.Json;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Search;

public sealed class SearchModuleService : IClientModuleService
{
    private static readonly string[] AllowedCommands = ["search.query"];
    private static readonly HashSet<string> AllowedKinds = ["tasks", "messages", "files"];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;

    public SearchModuleService(BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json)
    {
        _api = api; _session = session; _json = json;
    }

    public ClientModuleDescriptor Descriptor { get; } =
        new("search", "Поиск", "search", "/search", true);
    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF");
        if (command != "search.query") throw new InvalidOperationException("Команда Search не разрешена");
        var input = payload.Deserialize<SearchInput>(_json) ?? throw new InvalidOperationException("Поисковый запрос не указан");
        var query = input.Query.Trim();
        if (query.Length is < 2 or > 200) throw new InvalidOperationException("Введите от 2 до 200 символов");
        var kinds = (input.Kinds ?? Array.Empty<string>()).Distinct(StringComparer.Ordinal).ToArray();
        if (kinds.Any(kind => !AllowedKinds.Contains(kind))) throw new InvalidOperationException("Недопустимая область поиска");
        return await _api.SearchAsync(query, kinds, input.Take, input.Cursor, cancellationToken);
    }

    private sealed record SearchInput(string Query, IReadOnlyList<string>? Kinds, int Take = 30, string? Cursor = null);
}
