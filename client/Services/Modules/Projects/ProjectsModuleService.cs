using System.Text.Json;
using BelfProctor.Models.Platform;
using BelfProctor.Services.Platform;

namespace BelfProctor.Services.Modules.Projects;

public sealed class ProjectsModuleService : IClientModuleService
{
    private static readonly string[] AllowedCommands = ["projects.list", "projects.create", "projects.members", "projects.directory", "projects.setMember", "projects.labels", "projects.createLabel", "projects.sprints", "projects.createSprint", "projects.updateSprintStatus", "projects.views", "projects.createView", "projects.deleteView", "tasks.list", "tasks.create", "tasks.update", "tasks.reorder", "tasks.comments", "tasks.addComment", "tasks.audit", "tasks.attachFile", "tasks.removeAttachment", "tasks.setLabels", "tasks.setWatching"];
    private readonly BelfPlatformApi _api;
    private readonly Func<EmployeeSession?> _session;
    private readonly JsonSerializerOptions _json;

    public ProjectsModuleService(
        BelfPlatformApi api, Func<EmployeeSession?> session, JsonSerializerOptions json)
    {
        _api = api;
        _session = session;
        _json = json;
    }

    public ClientModuleDescriptor Descriptor { get; } =
        new("projects", "Проекты", "folder-kanban", "/projects", true);

    public IReadOnlyCollection<string> Commands => AllowedCommands;

    public async Task<object?> ExecuteAsync(
        string command, JsonElement payload, CancellationToken cancellationToken = default)
    {
        EnsureSession();
        return command switch
        {
            "projects.list" => await _api.GetProjectsAsync(cancellationToken),
            "projects.create" => await CreateProjectAsync(payload, cancellationToken),
            "projects.members" => await ProjectMembersAsync(payload, cancellationToken),
            "projects.directory" => await _api.GetEmployeeDirectoryAsync(cancellationToken),
            "projects.setMember" => await SetProjectMemberAsync(payload, cancellationToken),
            "projects.labels" => await ProjectLabelsAsync(payload, cancellationToken),
            "projects.createLabel" => await CreateLabelAsync(payload, cancellationToken),
            "projects.sprints" => await ProjectSprintsAsync(payload, cancellationToken),
            "projects.createSprint" => await CreateSprintAsync(payload, cancellationToken),
            "projects.updateSprintStatus" => await UpdateSprintStatusAsync(payload, cancellationToken),
            "projects.views" => await ProjectViewsAsync(payload, cancellationToken),
            "projects.createView" => await CreateViewAsync(payload, cancellationToken),
            "projects.deleteView" => await DeleteViewAsync(payload, cancellationToken),
            "tasks.list" => await ListTasksAsync(payload, cancellationToken),
            "tasks.create" => await CreateTaskAsync(payload, cancellationToken),
            "tasks.update" => await UpdateTaskAsync(payload, cancellationToken),
            "tasks.reorder" => await ReorderTasksAsync(payload, cancellationToken),
            "tasks.comments" => await TaskCommentsAsync(payload, cancellationToken),
            "tasks.addComment" => await AddTaskCommentAsync(payload, cancellationToken),
            "tasks.audit" => await TaskAuditAsync(payload, cancellationToken),
            "tasks.attachFile" => await AttachFileAsync(payload, cancellationToken),
            "tasks.removeAttachment" => await RemoveAttachmentAsync(payload, cancellationToken),
            "tasks.setLabels" => await SetLabelsAsync(payload, cancellationToken),
            "tasks.setWatching" => await SetWatchingAsync(payload, cancellationToken),
            _ => throw new InvalidOperationException("Команда Projects не разрешена"),
        };
    }

    private async Task<object> CreateProjectAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateProjectInput>(_json) ?? throw new InvalidOperationException("Проект не указан");
        return await _api.CreateProjectAsync(input.Key.Trim().ToUpperInvariant(), input.Name.Trim(), input.Description, cancellationToken);
    }

    private async Task<object?> SetProjectMemberAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<SetMemberInput>(_json) ?? throw new InvalidOperationException("Участник не указан");
        await _api.SetProjectMemberAsync(input.ProjectId, input.EmployeeId, input.Role, cancellationToken);
        return null;
    }

    private async Task<object> ProjectMembersAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ProjectInput>(_json) ?? throw new InvalidOperationException("Проект не указан");
        return await _api.GetProjectMembersAsync(input.ProjectId, cancellationToken);
    }

    private async Task<object> ListTasksAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ProjectInput>(_json)
            ?? throw new InvalidOperationException("Проект не указан");
        return await _api.GetProjectTasksAsync(input.ProjectId, cancellationToken);
    }

    private async Task<object> CreateTaskAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateTaskInput>(_json)
            ?? throw new InvalidOperationException("Задача не указана");
        if (string.IsNullOrWhiteSpace(input.Title)) throw new InvalidOperationException("Название задачи обязательно");
        return await _api.CreateProjectTaskAsync(
            input.ProjectId, input.Title.Trim(), input.Priority, input.Description,
            input.DueAt, input.AssigneeId, input.ParentTaskId, input.SprintId, cancellationToken);
    }

    private async Task<object> UpdateTaskAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<UpdateTaskInput>(_json)
            ?? throw new InvalidOperationException("Изменение задачи не указано");
        return await _api.UpdateProjectTaskAsync(
            input.TaskId, input.Version, input.Status, input.Priority, input.Title,
            input.Description, input.AssigneeId, input.DueAt, input.ClearAssignee,
            input.ClearDueAt, input.ClearDescription, input.ParentTaskId, input.SprintId,
            input.ClearParentTask, input.ClearSprint, cancellationToken);
    }

    private async Task<object> TaskCommentsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<TaskInput>(_json) ?? throw new InvalidOperationException("Задача не указана");
        return await _api.GetTaskCommentsAsync(input.TaskId, cancellationToken);
    }

    private async Task<object> AddTaskCommentAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CommentInput>(_json) ?? throw new InvalidOperationException("Комментарий не указан");
        if (string.IsNullOrWhiteSpace(input.Body)) throw new InvalidOperationException("Комментарий пустой");
        return await _api.AddTaskCommentAsync(input.TaskId, input.Body.Trim(), cancellationToken);
    }

    private async Task<object> TaskAuditAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<TaskInput>(_json) ?? throw new InvalidOperationException("Задача не указана");
        return await _api.GetTaskAuditAsync(input.TaskId, cancellationToken);
    }

    private async Task<object?> AttachFileAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<TaskFileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        await _api.AttachFileToTaskAsync(input.TaskId, input.FileId, cancellationToken);
        return null;
    }

    private async Task<object?> RemoveAttachmentAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<TaskFileInput>(_json) ?? throw new InvalidOperationException("Файл не указан");
        await _api.RemoveTaskAttachmentAsync(input.TaskId, input.FileId, cancellationToken);
        return null;
    }

    private async Task<object> ProjectLabelsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ProjectInput>(_json) ?? throw new InvalidOperationException("Проект не указан");
        return await _api.GetProjectLabelsAsync(input.ProjectId, cancellationToken);
    }

    private async Task<object> CreateLabelAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateLabelInput>(_json) ?? throw new InvalidOperationException("Метка не указана");
        return await _api.CreateProjectLabelAsync(input.ProjectId, input.Name.Trim(), input.Color, cancellationToken);
    }

    private async Task<object?> SetLabelsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<TaskLabelsInput>(_json) ?? throw new InvalidOperationException("Метки не указаны");
        await _api.SetTaskLabelsAsync(input.TaskId, input.LabelIds, cancellationToken); return null;
    }

    private async Task<object?> SetWatchingAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<WatchingInput>(_json) ?? throw new InvalidOperationException("Задача не указана");
        await _api.SetTaskWatchingAsync(input.TaskId, input.Watching, cancellationToken); return null;
    }

    private async Task<object> ProjectSprintsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ProjectInput>(_json) ?? throw new InvalidOperationException("Проект не указан");
        return await _api.GetProjectSprintsAsync(input.ProjectId, cancellationToken);
    }

    private async Task<object> CreateSprintAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateSprintInput>(_json) ?? throw new InvalidOperationException("Спринт не указан");
        return await _api.CreateProjectSprintAsync(input.ProjectId, input.Name.Trim(), input.Goal, input.Status, input.StartsAt, input.EndsAt, cancellationToken);
    }

    private async Task<object> UpdateSprintStatusAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<UpdateSprintStatusInput>(_json) ?? throw new InvalidOperationException("Спринт не указан");
        return await _api.UpdateProjectSprintStatusAsync(input.ProjectId, input.SprintId, input.Status, cancellationToken);
    }

    private async Task<object> ProjectViewsAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ProjectInput>(_json) ?? throw new InvalidOperationException("Проект не указан");
        return await _api.GetProjectViewsAsync(input.ProjectId, cancellationToken);
    }

    private async Task<object> CreateViewAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<CreateViewInput>(_json) ?? throw new InvalidOperationException("Представление не указано");
        return await _api.CreateProjectViewAsync(input.ProjectId, input.Name.Trim(), input.Filters, cancellationToken);
    }

    private async Task<object?> DeleteViewAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<DeleteViewInput>(_json) ?? throw new InvalidOperationException("Представление не указано");
        await _api.DeleteProjectViewAsync(input.ProjectId, input.ViewId, cancellationToken); return null;
    }

    private async Task<object?> ReorderTasksAsync(JsonElement payload, CancellationToken cancellationToken)
    {
        var input = payload.Deserialize<ReorderInput>(_json) ?? throw new InvalidOperationException("Порядок задач не указан");
        await _api.ReorderProjectTasksAsync(input.ProjectId, input.Status, input.TaskIds, cancellationToken); return null;
    }

    private void EnsureSession()
    {
        if (_session() is null) throw new InvalidOperationException("Сначала войдите в BELF");
    }

    private sealed record ProjectInput(string ProjectId);
    private sealed record CreateProjectInput(string Key, string Name, string? Description);
    private sealed record SetMemberInput(string ProjectId, string EmployeeId, string Role);
    private sealed record TaskInput(string TaskId);
    private sealed record CommentInput(string TaskId, string Body);
    private sealed record TaskFileInput(string TaskId, string FileId);
    private sealed record CreateLabelInput(string ProjectId, string Name, string Color);
    private sealed record TaskLabelsInput(string TaskId, IReadOnlyCollection<string> LabelIds);
    private sealed record WatchingInput(string TaskId, bool Watching);
    private sealed record CreateSprintInput(string ProjectId, string Name, string? Goal, string Status, DateTimeOffset? StartsAt, DateTimeOffset? EndsAt);
    private sealed record UpdateSprintStatusInput(string ProjectId, string SprintId, string Status);
    private sealed record CreateViewInput(string ProjectId, string Name, JsonElement Filters);
    private sealed record DeleteViewInput(string ProjectId, string ViewId);
    private sealed record ReorderInput(string ProjectId, string Status, IReadOnlyCollection<string> TaskIds);
    private sealed record CreateTaskInput(
        string ProjectId, string Title, string Priority, string? Description,
        DateTimeOffset? DueAt, string? AssigneeId, string? ParentTaskId, string? SprintId);
    private sealed record UpdateTaskInput(
        string TaskId, int Version, string? Status, string? Priority, string? Title,
        string? Description, string? AssigneeId, DateTimeOffset? DueAt,
        string? ParentTaskId, string? SprintId, bool ClearAssignee = false,
        bool ClearDueAt = false, bool ClearDescription = false,
        bool ClearParentTask = false, bool ClearSprint = false);
}
