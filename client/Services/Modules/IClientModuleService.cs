using System.Text.Json;

namespace BelfProctor.Services.Modules;

public sealed record ClientModuleDescriptor(
    string Id, string DisplayName, string Icon, string Route, bool Available);

public interface IClientModuleService
{
    ClientModuleDescriptor Descriptor { get; }
    IReadOnlyCollection<string> Commands { get; }
    Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default);
}

public sealed record ClientModuleEvent(string ModuleId, string Type, object? Payload);

public interface IClientModuleEventSource
{
    event EventHandler<ClientModuleEvent>? EventRaised;
}
