using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data.Services;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Репозиторий внешних условий
/// </summary>
public class ExternalConditionRepository(
    StorageContext context,
    INotificationService notificationService,
    ITaskRecurrenceService? recurrenceService = null)
    : BaseRepository<ExternalCondition>(context, notificationService), IExternalConditionRepository
{
    private readonly ITaskRecurrenceService _recurrenceService = recurrenceService ?? new TaskRecurrenceService();

    protected override DbSet<ExternalCondition> GetDbSet() => Context.ExternalConditions;

    public ExternalCondition? GetByName(string name)
    {
        return GetAll().FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
    }

    public ExternalCondition GetOrCreate(string name)
    {
        var existing = GetByName(name);
        if (existing != null) return existing;

        ExternalCondition condition = new()
        {
            Name = name,
            BackgroundColor = GeneratePastelColor(),
            IsActive = false
        };
        Add(condition);
        return condition;
    }

    public List<ExternalCondition> GetPopularConditions(int count)
    {
        if (count <= 0) return [];

        var all = GetAll();
        var actualCounts = GetActualUsageCounts();

        return [.. all
            .OrderByDescending(c => actualCounts.Count > 0 ? actualCounts.GetValueOrDefault(c.Id, 0) : c.UsageCount)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(count)];
    }

    public List<ExternalCondition> SearchByName(string query, int limit = 10)
    {
        if (string.IsNullOrWhiteSpace(query)) return [];

        var actualCounts = GetActualUsageCounts();

        return [.. GetAll()
            .Where(c => c.Name.Contains(query, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(c => actualCounts.Count > 0 ? actualCounts.GetValueOrDefault(c.Id, 0) : c.UsageCount)
            .ThenBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase)
            .Take(limit)];
    }

    private Dictionary<int, int> GetActualUsageCounts()
    {
        return Context.TaskConditions
            .AsNoTracking()
            .GroupBy(tc => tc.ConditionId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionary(x => x.Key, x => x.Count);
    }

    public List<TaskItem> GetTasksUnblockedByConditionToggle(int conditionId, bool newIsActive)
    {
        var candidates = Context.Tasks
            .AsNoTracking()
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
            .Where(t => t.Status == Core.Enums.TaskStatus.Blocked
                        && t.Conditions.Any(tc => tc.ConditionId == conditionId))
            .ToList();

        return
        [
            .. candidates.Where(t =>
            {
                var allConditionsSatisfied = t.Conditions.All(tc =>
                {
                    var effectiveActive = tc.ConditionId == conditionId
                        ? newIsActive
                        : tc.Condition?.IsActive ?? false;
                    return effectiveActive == tc.RequireActive;
                });

                var hasActiveBlocker = t.InverseRelations.Any(r =>
                    r.Type == Core.Enums.RelationType.Blocks
                    && r.SourceTask is { IsActive: true });

                return allConditionsSatisfied && !hasActiveBlocker;
            })
        ];
    }

    public List<TaskItem> GetTasksUnblockedByConditionDelete(int conditionId)
    {
        var candidates = Context.Tasks
            .AsNoTracking()
            .Include(t => t.Conditions).ThenInclude(tc => tc.Condition)
            .Include(t => t.InverseRelations).ThenInclude(r => r.SourceTask)
            .Where(t => t.Status == Core.Enums.TaskStatus.Blocked
                        && t.Conditions.Any(tc => tc.ConditionId == conditionId))
            .ToList();

        return
        [
            .. candidates.Where(t =>
            {
                var remainingSatisfied = t.Conditions
                    .Where(tc => tc.ConditionId != conditionId)
                    .All(tc => (tc.Condition?.IsActive ?? false) == tc.RequireActive);

                var hasActiveBlocker = t.InverseRelations.Any(r =>
                    r.Type == Core.Enums.RelationType.Blocks
                    && r.SourceTask is { IsActive: true });

                return remainingSatisfied && !hasActiveBlocker;
            })
        ];
    }

    public void ToggleConditionActive(int conditionId, bool isActive)
    {
        var condition = Context.ExternalConditions.Find(conditionId);
        if (condition == null) return;

        condition.IsActive = isActive;
        condition.LastChangesOn = DateTime.UtcNow;
        Context.SaveChanges();

        // Выполняем нормализацию дат (назначение дат для активированных и сброс для деактивированных задач)
        TaskDateNormalizer.NormalizeDateSources(Context, _recurrenceService);
        Context.SaveChanges();

        // Пересчитываем статусы всех заблокированных/запланированных задач
        PriorityEscalationPlanner planner = new(new TaskRepository(Context, NotificationService, _recurrenceService));
        planner.UpdateBlockedStatuses(saveChanges: false);

        Context.SaveChanges();
        NotifyChanged();
        NotificationService.NotifySettingsChanged();
    }

    public void DeleteCondition(int conditionId)
    {
        var condition = Context.ExternalConditions.Find(conditionId);
        if (condition == null) return;

        var taskConditions = Context.TaskConditions.Where(tc => tc.ConditionId == conditionId).ToList();
        if (taskConditions.Count > 0)
        {
            Context.TaskConditions.RemoveRange(taskConditions);
        }

        Context.ExternalConditions.Remove(condition);
        Context.SaveChanges();

        // Пересчитываем статусы освободившихся задач
        PriorityEscalationPlanner planner = new(new TaskRepository(Context, NotificationService, _recurrenceService));
        planner.UpdateBlockedStatuses(saveChanges: false);

        Context.SaveChanges();
        NotifyChanged();
        NotificationService.NotifySettingsChanged();
    }

    public void IncrementUsage(int conditionId)
    {
        UpdatePartial(conditionId, c =>
        {
            c.UsageCount++;
            c.LastUsedDate = DateTime.UtcNow;
        });
    }

    public void DecrementUsage(int conditionId)
    {
        if (conditionId <= 0) return;

        var condition = Context.ExternalConditions.Find(conditionId);
        if (condition == null) return;

        condition.UsageCount = Math.Max(0, condition.UsageCount - 1);
        Context.SaveChanges();
        NotifyChanged();
    }

    private static readonly string[] PastelColors =
    [
        "#FFB3BA", "#FFDFBA", "#FFFFBA", "#BAFFC9", "#BAE1FF",
        "#E0BBE4", "#FEC8D8", "#D4F0F0", "#CCE2CB", "#B6CFB6",
        "#97C1A9", "#FCB9AA", "#FFDBCC", "#ECEAE4", "#A2E1DB"
    ];

    private static string GeneratePastelColor()
    {
        return PastelColors[Random.Shared.Next(PastelColors.Length)];
    }
}
