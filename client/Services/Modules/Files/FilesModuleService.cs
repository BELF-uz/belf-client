using System.Text.Json;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;
using WpfSaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace BelfProctor.Services.Modules.Files;

public sealed class FilesModuleService : IClientModuleService
{
    private static readonly string[] AllowedCommands = [
        "files.list", "files.get", "files.folders", "files.createFolder", "files.pickAndUpload", "files.save",
        "files.update", "files.delete", "files.restore", "files.versions", "files.pickVersion", "files.saveVersion"
    ];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;

    public FilesModuleService(BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json)
    {
        _api = api; _session = session; _json = json;
    }

    public ClientModuleDescriptor Descriptor { get; } =
        new("files", "Файлы", "files", "/files", true);
    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        EnsureSession();
        return command switch
        {
            "files.list" => await ListAsync(payload, cancellationToken),
            "files.get" => await GetAsync(payload, cancellationToken),
            "files.folders" => await FoldersAsync(payload, cancellationToken),
            "files.createFolder" => await CreateFolderAsync(payload, cancellationToken),
            "files.pickAndUpload" => await PickAndUploadAsync(payload, cancellationToken),
            "files.save" => await SaveAsync(payload, cancellationToken),
            "files.update" => await UpdateAsync(payload, cancellationToken),
            "files.delete" => await DeleteAsync(payload, cancellationToken),
            "files.restore" => await RestoreAsync(payload, cancellationToken),
            "files.versions" => await VersionsAsync(payload, cancellationToken),
            "files.pickVersion" => await PickVersionAsync(payload, cancellationToken),
            "files.saveVersion" => await SaveVersionAsync(payload, cancellationToken),
            _ => throw new InvalidOperationException("Команда Files не разрешена"),
        };
    }

    private async Task<object> ListAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? new ListInput(null, false) : payload.Deserialize<ListInput>(_json) ?? new ListInput(null, false);
        return await _api.GetFilesAsync(input.FolderId, input.Deleted, cancellationToken);
    }

    private async Task<object> FoldersAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? new FolderInput(null) : payload.Deserialize<FolderInput>(_json) ?? new FolderInput(null);
        return await _api.GetFileFoldersAsync(input.ParentId, cancellationToken);
    }

    private async Task<object> GetAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<FileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        return await _api.GetFileAsync(input.FileId, cancellationToken);
    }

    private async Task<object> CreateFolderAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateFolderInput>(_json) ?? throw new InvalidOperationException("Папка не указана");
        if (string.IsNullOrWhiteSpace(input.Name)) throw new InvalidOperationException("Название папки обязательно");
        return await _api.CreateFileFolderAsync(input.Name.Trim(), input.ParentId, cancellationToken);
    }

    private async Task<object?> PickAndUploadAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null
            ? new UploadInput(null) : payload.Deserialize<UploadInput>(_json) ?? new UploadInput(null);
        var dialog = new WpfOpenFileDialog { Title = "Загрузить файл в BELF", Multiselect = false };
        return dialog.ShowDialog() == true
            ? await _api.UploadFileAsync(dialog.FileName, input.FolderId, cancellationToken)
            : null;
    }

    private async Task<object> UpdateAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<UpdateInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        return await _api.UpdateFileAsync(input.FileId, input.Name.Trim(), input.FolderId, input.ExpectedUpdatedAt, cancellationToken);
    }

    private async Task<object?> DeleteAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<FileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        await _api.DeleteFileAsync(input.FileId, cancellationToken);
        return null;
    }

    private async Task<object> RestoreAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<FileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        return await _api.RestoreFileAsync(input.FileId, cancellationToken);
    }

    private async Task<object> VersionsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<FileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        return await _api.GetFileVersionsAsync(input.FileId, cancellationToken);
    }

    private async Task<object?> PickVersionAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<VersionUploadInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        var dialog = new WpfOpenFileDialog { Title = "Выбрать новую версию документа", Multiselect = false };
        return dialog.ShowDialog() == true
            ? await _api.UploadFileVersionAsync(input.FileId, input.ExpectedVersion, dialog.FileName, cancellationToken)
            : null;
    }

    private async Task<object> SaveVersionAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<VersionSaveInput>(_json) ?? throw new InvalidOperationException("Версия не указана");
        var dialog = new WpfSaveFileDialog { Title = "Сохранить версию документа", FileName = input.Name, OverwritePrompt = true };
        if (dialog.ShowDialog() != true) return new { saved = false };
        await _api.DownloadFileVersionAsync(input.FileId, input.Version, dialog.FileName, cancellationToken);
        return new { saved = true };
    }

    private async Task<object> SaveAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<SaveInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        var dialog = new WpfSaveFileDialog { Title = "Сохранить файл BELF", FileName = input.Name, OverwritePrompt = true };
        if (dialog.ShowDialog() != true) return new { saved = false };
        await _api.DownloadFileAsync(input.FileId, dialog.FileName, cancellationToken);
        return new { saved = true };
    }

    private void EnsureSession() { if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF"); }
    private sealed record SaveInput(string FileId, string Name);
    private sealed record FileInput(string FileId);
    private sealed record ListInput(string? FolderId, bool Deleted);
    private sealed record FolderInput(string? ParentId);
    private sealed record UploadInput(string? FolderId);
    private sealed record CreateFolderInput(string Name, string? ParentId);
    private sealed record UpdateInput(string FileId, string Name, string? FolderId, DateTimeOffset ExpectedUpdatedAt);
    private sealed record VersionUploadInput(string FileId, int ExpectedVersion);
    private sealed record VersionSaveInput(string FileId, int Version, string Name);
}
