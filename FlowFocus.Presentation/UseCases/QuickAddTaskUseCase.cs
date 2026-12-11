using FlowFocus.Core;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.UseCases;

public sealed record QuickAddResult(bool Added, TaskItem? Task, bool Recalculated);

/// <summary>
/// Сценарий быстрого добавления ненастроенной задачи.
/// </summary>
public sealed class QuickAddTaskUseCase(
    ITaskRepository taskRepo,
    ISettingsRepository settingsRepo,
    IPlannerService plannerService)
{
    public QuickAddResult AddUnconfigured(string? title)
    {
        if (string.IsNullOrWhiteSpace(title))
        {
            return new QuickAddResult(false, null, false);
        }

        TaskItem task = new()
        {
            Title = title.Trim(),
            Status = TaskStatus.NotConfigured,
            CreatedDate = DateTime.UtcNow
        };

        taskRepo.Add(task);

        var settings = settingsRepo.GetUserSettings();
        var recalculated = settings?.AutoDistributeEnabled == true;
        if (recalculated)
        {
            plannerService.RecalculateAll(settings!);
        }

        return new QuickAddResult(true, task, recalculated);
    }
}
