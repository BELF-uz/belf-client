using System.Text.Json;

namespace BelfProctor.Services.Modules;

public sealed class ClientModuleCatalog : IAsyncDisposable
{
    private readonly IReadOnlyList<IClientModuleService> _modules;
    private readonly IReadOnlyDictionary<string, IClientModuleService> _commands;

    public ClientModuleCatalog(IEnumerable<IClientModuleService> modules)
    {
        _modules = modules.ToList();
        var duplicate = _modules.SelectMany(module => module.Commands)
            .GroupBy(command => command, StringComparer.Ordinal)
            .FirstOrDefault(group => group.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException($"Команда модуля зарегистрирована дважды: {duplicate.Key}");
        _commands = _modules
            .SelectMany(module => module.Commands.Select(command => (command, module)))
            .ToDictionary(item => item.command, item => item.module, StringComparer.Ordinal);
        foreach (var source in _modules.OfType<IClientModuleEventSource>()) source.EventRaised += ForwardEvent;
    }

    public event EventHandler<ClientModuleEvent>? EventRaised;

    public IReadOnlyList<ClientModuleDescriptor> List(IReadOnlySet<string>? licensedModules = null) =>
        _modules.Select(module => module.Descriptor)
            .Where(module => module.Available && (licensedModules is null || licensedModules.Contains(module.Id)))
            .ToList();

    public async Task<object?> ExecuteAsync(
        string command, JsonElement payload, IReadOnlySet<string>? licensedModules = null,
        CancellationToken cancellationToken = default)
    {
        if (!_commands.TryGetValue(command, out var module) || !module.Descriptor.Available ||
            (licensedModules is not null && !licensedModules.Contains(module.Descriptor.Id)))
            throw new InvalidOperationException("Команда модуля не разрешена");
        return await module.ExecuteAsync(command, payload, cancellationToken);
    }

    private void ForwardEvent(object? sender, ClientModuleEvent value) => EventRaised?.Invoke(this, value);

    public async ValueTask DisposeAsync()
    {
        foreach (var source in _modules.OfType<IClientModuleEventSource>()) source.EventRaised -= ForwardEvent;
        foreach (var disposable in _modules.OfType<IAsyncDisposable>()) await disposable.DisposeAsync();
    }
}
