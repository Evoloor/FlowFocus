using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.UseCases;

public sealed record SettingsSnapshot(
    UserSettings Settings,
    int DailyTimeHours,
    List<PriorityDraft> Priorities,
    List<ExternalCondition> Conditions);

public sealed record SettingsOperationResult(bool Success, string? ErrorMessage = null);

public sealed record PriorityDeleteResult(bool Deleted, string? BlockReason = null);

/// <summary>
/// Сценарий загрузки и сохранения настроек пользователя, приоритетов и внешних условий.
/// </summary>
#pragma warning disable CA1822 // Методы сценария вызываются через внедряемый экземпляр
public sealed class SettingsUseCase(
    ISettingsRepository settingsRepo,
    IPriorityRepository priorityRepo,
    IExternalConditionRepository conditionRepo,
    INotificationService notificationService,
    IPlannerService plannerService)
{
    public SettingsSnapshot Load()
    {
        var settings = settingsRepo.GetUserSettings();
        var dailyTimeHours = settings.DailyTimeLimit / 60;
        var conditions = conditionRepo.GetAll();
        var priorities = priorityRepo.GetAllOrdered()
            .Select(p => new PriorityDraft
            {
                Id = p.Id,
                Order = p.Order,
                Name = p.Name,
                Color = p.Color
            })
            .ToList();

        return new SettingsSnapshot(settings, dailyTimeHours, priorities, conditions);
    }

    public ExternalCondition? AddCondition(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        return conditionRepo.GetOrCreate(name.Trim());
    }

    public List<ExternalCondition> GetConditions() => conditionRepo.GetAll();

    public IReadOnlyList<TaskItem> ToggleConditionActive(int conditionId, bool isActive)
    {
        var unblocked = conditionRepo.GetTasksUnblockedByConditionToggle(conditionId, isActive);
        conditionRepo.ToggleConditionActive(conditionId, isActive);
        foreach (var task in unblocked)
        {
            task.Status = Core.Enums.TaskStatus.Planned;
        }
        return unblocked;
    }

    public IReadOnlyList<TaskItem> DeleteCondition(int conditionId)
    {
        var unblocked = conditionRepo.GetTasksUnblockedByConditionDelete(conditionId);
        conditionRepo.DeleteCondition(conditionId);
        foreach (var task in unblocked)
        {
            task.Status = Core.Enums.TaskStatus.Planned;
        }
        return unblocked;
    }

    public void ReorderPriorities(List<PriorityDraft> items, PriorityDraft movedItem, int newIndex)
    {
        items.Remove(movedItem);
        var clampedIndex = Math.Clamp(newIndex, 0, items.Count);
        items.Insert(clampedIndex, movedItem);

        for (var i = 0; i < items.Count; i++)
        {
            items[i].Order = i + 1;
        }
    }

    public PriorityDraft AddPriority(List<PriorityDraft> items, IReadOnlyList<string> colorPalette)
    {
        var newId = items.Any(p => p.Id <= 0)
            ? items.Where(p => p.Id <= 0).Min(p => p.Id) - 1
            : -1;

        var unusedColor = colorPalette.FirstOrDefault(c => items.All(p => p.Color != c)) ?? "#808080";

        PriorityDraft created = new()
        {
            Id = newId,
            Name = "Новый приоритет",
            Color = unusedColor,
            Order = items.Count + 1
        };

        items.Add(created);
        return created;
    }

    public PriorityDeleteResult DeletePriority(UserSettings settings, List<PriorityDraft> items, PriorityDraft item)
    {
        if (items.Count <= 1)
        {
            return new PriorityDeleteResult(false, "Нельзя удалить последний приоритет");
        }

        if (settings.DefaultPriorityId == item.Id)
        {
            settings.DefaultPriorityId = null;
        }

        items.Remove(item);

        for (var i = 0; i < items.Count; i++)
        {
            items[i].Order = i + 1;
        }

        return new PriorityDeleteResult(true);
    }

    public SettingsOperationResult UpdatePrivacyMode(UserSettings settings, bool hideTaskTitlesDefault)
    {
        settings.HideTaskTitlesDefault = hideTaskTitlesDefault;
        try
        {
            settingsRepo.UpdateSettings(settings);
            notificationService.NotifySettingsChanged();
            return new SettingsOperationResult(true);
        }
        catch (Exception ex)
        {
            return new SettingsOperationResult(false, ex.Message);
        }
    }

    public void ResetToDefaults(UserSettings settings, out int dailyTimeHours)
    {
        settings.DayStartHour = 5;
        settings.DailyTaskLimit = 10;
        settings.DailyComplexityLimit = 100;
        dailyTimeHours = 8;
        settings.AutoDistributeEnabled = false;
        settings.HideTaskTitlesDefault = false;
        settings.DefaultPriorityId = null;
        settings.SuppressCompleteWithOpenSubtasksWarning = false;
    }

    public SettingsOperationResult Save(UserSettings settings, int dailyTimeHours, List<PriorityDraft> priorityItems)
    {
        if (priorityItems.Count == 0)
        {
            return new SettingsOperationResult(false, "Нельзя сохранить пустой список приоритетов");
        }

        try
        {
            var keptIds = priorityItems.Where(p => p.Id > 0).Select(p => p.Id).ToHashSet();
            var removedIds = priorityRepo.GetAllOrdered()
                .Where(p => !keptIds.Contains(p.Id))
                .Select(p => p.Id)
                .ToList();

            foreach (var removedId in removedIds)
            {
                priorityRepo.Delete(removedId);
            }

            for (var i = 0; i < priorityItems.Count; i++)
            {
                priorityItems[i].Order = i + 1;
            }

            Dictionary<int, int> tempIdToRealId = [];
            foreach (var item in priorityItems)
            {
                PriorityLevel priority = new()
                {
                    Id = item.Id > 0 ? item.Id : 0,
                    Order = item.Order,
                    Name = item.Name,
                    Color = item.Color
                };

                if (item.Id > 0)
                {
                    priorityRepo.Update(priority);
                }
                else
                {
                    var tempId = item.Id;
                    priorityRepo.Add(priority);
                    item.Id = priority.Id;
                    tempIdToRealId[tempId] = priority.Id;
                }
            }

            priorityRepo.Reorder([.. priorityItems.Where(p => p.Id > 0).Select(p => p.Id)]);

            if (settings.DefaultPriorityId is { } defaultId)
            {
                if (tempIdToRealId.TryGetValue(defaultId, out var realId))
                {
                    settings.DefaultPriorityId = realId;
                }
                else if (defaultId <= 0)
                {
                    settings.DefaultPriorityId = null;
                }
            }

            var previousSettings = settingsRepo.GetUserSettings();
            var newDailyTimeLimit = dailyTimeHours * 60;
            var dailyLimitsChanged = previousSettings.DailyTaskLimit != settings.DailyTaskLimit
                || previousSettings.DailyComplexityLimit != settings.DailyComplexityLimit
                || previousSettings.DailyTimeLimit != newDailyTimeLimit;

            settings.DailyTimeLimit = newDailyTimeLimit;
            settingsRepo.UpdateSettings(settings);

            if (settings.AutoDistributeEnabled && dailyLimitsChanged)
            {
                plannerService.DistributeTasks(settings);
            }

            notificationService.NotifySettingsChanged();
            return new SettingsOperationResult(true);
        }
        catch (Exception ex)
        {
            return new SettingsOperationResult(false, ex.Message);
        }
    }
}
#pragma warning restore CA1822
