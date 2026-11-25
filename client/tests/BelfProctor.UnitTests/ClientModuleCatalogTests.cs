using System.Text.Json;
using BelfProctor.Services.Modules;
using Xunit;

namespace BelfProctor.UnitTests;

public class ClientModuleCatalogTests
{
    [Fact]
    public void Constructor_RejectsDuplicateBridgeCommands()
    {
        var modules = new[] {
            new FakeModule("first", true, "tasks.list"),
            new FakeModule("second", true, "tasks.list"),
        };

        Assert.Throws<InvalidOperationException>(() => new ClientModuleCatalog(modules));
    }

    [Fact]
    public void List_HidesUnavailableModules()
    {
        var catalog = new ClientModuleCatalog([
            new FakeModule("projects", true, "projects.list"),
            new FakeModule("licensed-later", false, "later.list"),
        ]);

        var module = Assert.Single(catalog.List());
        Assert.Equal("projects", module.Id);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsUnknownCommand()
    {
        var catalog = new ClientModuleCatalog([new FakeModule("projects", true, "projects.list")]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            catalog.ExecuteAsync("system.execute", default));
    }

    [Fact]
    public void List_HidesModulesOutsideLicense()
    {
        var catalog = new ClientModuleCatalog([
            new FakeModule("projects", true, "projects.list"),
            new FakeModule("files", true, "files.list"),
        ]);

        var module = Assert.Single(catalog.List(new HashSet<string> { "projects" }));
        Assert.Equal("projects", module.Id);
    }

    [Fact]
    public async Task ExecuteAsync_RejectsCommandOutsideLicense()
    {
        var catalog = new ClientModuleCatalog([new FakeModule("projects", true, "projects.list")]);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            catalog.ExecuteAsync("projects.list", default, new HashSet<string>()));
    }

    private sealed class FakeModule(string id, bool available, params string[] commands) : IClientModuleService
    {
        public ClientModuleDescriptor Descriptor { get; } = new(id, id, "icon", $"/{id}", available);
        public IReadOnlyCollection<string> Commands { get; } = commands;
        public Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default) =>
            Task.FromResult<object?>(null);
    }
}
