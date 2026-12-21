using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Presentation.Editor;

/// <summary>
/// Состояние черновика, предпроверки, валидация, ветвление пересчёта и сохранение редактора задачи.
/// </summary>
public sealed class TaskEditorState(
    ITaskRepository taskRepo,
    ISettingsRepository settingsRepo,
    IPriorityRepository priorityRepo,
    ITagRepository tagRepo,
    IExternalConditionRepository conditionRepo,
    ITagSessionService tagSessionService,
    IPlannerService plannerService,
    INotificationService notificationService)
{
    private readonly TaskEditorLabelState _labels = new(tagRepo, conditionRepo, tagSessionService);

    public TaskItem Task { get; private set; } = new();
    public DateTime? ScheduledDate { get; private set; }
    public int? EstimatedValue { get; set; }
    public TimeFormat TimeFormat { get; set; } = TimeFormat.Minutes;
    public bool IsEdit { get; private set; }

    public List<PriorityLevel> Priorities { get; private set; } = [];
    public List<TaskItem> AvailableTasks { get; private set; } = [];
    public List<Tag> SuggestedTags => _labels.SuggestedTags;
    public List<Tag> SelectedTags => _labels.SelectedTags;
    public HashSet<int> SelectedTagIds => _labels.SelectedTagIds;
    public List<ExternalCondition> SuggestedConditions => _labels.SuggestedConditions;
    public List<ExternalCondition> SelectedConditions => _labels.SelectedConditions;
    public HashSet<int> SelectedConditionIds => _labels.SelectedConditionIds;
    public Dictionary<int, bool> ConditionRequirements => _labels.ConditionRequirements;
    public List<SubtaskDto> Subtasks { get; private set; } = [];
    public List<RelationDto> Relations { get; private set; } = [];
    public List<EscalationDto> Escalations { get; private set; } = [];

    /// <summary>
    /// Признак того, что поле времени основной задачи заблокировано (режим суммы подзадач).
    /// </summary>
    public bool IsParentTimeLockedBySubtasks =>
        Subtasks.Any(s => !s.IsDeleted && s.EstimatedMinutes is > 0 && (s.Status != TaskStatus.Irrelevant || s.IsAutoIrrelevant));

    public bool ShouldShowEscalationTable
    {
        get
        {
            var highestPriority = Priorities.FirstOrDefault();
            if (highestPriority == null) return false;

            return Task.PriorityId == null || Task.PriorityId != highestPriority.Id || Escalations.Count > 0;
        }
    }

    private TaskItem? _originalTask;
    private TaskItem? _existingSource;
    private UserSettings? _settings;
    private readonly List<int> _relationsToRemove = [];
    private List<RelationDto>? _relationsBackupBeforeRecurring;
    private List<int>? _removedRelationIdsByRecurring;
    private List<(int? Id, RelationType Type, int TargetTaskId, RelationScope Scope)> _initialRelationSnapshot = [];
    private bool _wasRecurring;
    private bool _openedFromOverduePanel;
    private string _initialDirtySignature = string.Empty;

    public bool HasUnsavedChanges => BuildDirtySignature() != _initialDirtySignature;

    public void Initialize(TaskItem? existingTask = null, string? initialTitle = null, bool openedFromOverduePanel = false)
    {
        _settings = settingsRepo.GetUserSettings();
        Priorities = priorityRepo.GetAllOrdered();
        AvailableTasks = taskRepo.GetTasksForAutocomplete();
        _relationsToRemove.Clear();
        _relationsBackupBeforeRecurring = null;
        _removedRelationIdsByRecurring = null;
        _initialRelationSnapshot = [];
        _openedFromOverduePanel = openedFromOverduePanel;

        if (existingTask != null)
        {
            IsEdit = true;
            var source = existingTask;
            if (existingTask is { Id: > 0 })
            {
                var repoVersion = taskRepo.GetById(existingTask.Id);
                if (repoVersion != null) source = repoVersion;
            }

            _existingSource = source;
            Task = new TaskItem(source);
            _originalTask = new TaskItem(source);
            LoadExistingTaskData(source);

            Task.PriorityId ??= _settings?.DefaultPriorityId;
        }
        else
        {
            IsEdit = false;
            _existingSource = null;
            _originalTask = null;
            Task = new TaskItem
            {
                Title = initialTitle ?? string.Empty,
                Status = TaskStatus.Planned,
                CreatedDate = DateTime.UtcNow,
                PriorityId = _settings?.DefaultPriorityId
            };

            _labels.Reset();
            Subtasks = [];
            Relations = [];
            Escalations = [];
        }

        // В поле ввода даты отображается только Manual дата; AutoFixed/AutoFlexible отображаются как null ("Автоматически").
        ScheduledDate = Task.DateSource == DateSource.Manual ? Task.ScheduledDate : null;
        (EstimatedValue, TimeFormat) = EstimatedTimeConverter.FromMinutes(Task.EstimatedMinutes);
        _wasRecurring = Task.IsRecurring;

        RefreshSuggestedTags();
        RefreshSuggestedConditions();
        _initialDirtySignature = BuildDirtySignature();
    }

    public void SetScheduledDate(DateTime? value)
    {
        ScheduledDate = value;
        Task.ScheduledDate = value;
        Task.DateSource = value.HasValue
            ? DateSource.Manual
            : (Task.IsRecurring ? DateSource.AutoFixed : DateSource.AutoFlexible);
        if (value.HasValue)
        {
            ClearSnooze();
        }
    }

    public void ClearSnooze()
    {
        Task.SnoozedUntilDate = null;
        Task.IsSnoozeActive = false;
    }

    public void SetRecurring(bool isRecurring)
    {
        var becameRecurring = isRecurring && !_wasRecurring;
        _wasRecurring = isRecurring;
        Task.IsRecurring = isRecurring;

        if (isRecurring)
        {
            if (becameRecurring)
            {
                _relationsBackupBeforeRecurring = [.. Relations];
                _removedRelationIdsByRecurring = [.. Relations
                    .Where(r => r.Id is > 0)
                    .Select(r => r.Id!.Value)
                    .Where(id => !_relationsToRemove.Contains(id))];
                _relationsToRemove.AddRange(_removedRelationIdsByRecurring);
                Relations.Clear();
            }

            if (Task.DateSource != DateSource.Manual)
            {
                Task.DateSource = DateSource.AutoFixed;
                ScheduledDate = null;
                Task.ScheduledDate = null;
            }
        }
        else
        {
            var wasManual = Task.DateSource == DateSource.Manual;
            Task.ResetRecurrence();

            if (_relationsBackupBeforeRecurring != null && Relations.Count == 0)
            {
                Relations.AddRange(_relationsBackupBeforeRecurring);
                if (_removedRelationIdsByRecurring != null)
                {
                    foreach (var relId in _removedRelationIdsByRecurring)
                    {
                        _relationsToRemove.Remove(relId);
                    }
                }
            }

            _relationsBackupBeforeRecurring = null;
            _removedRelationIdsByRecurring = null;

            foreach (var rel in Relations)
            {
                if (rel.Scope != RelationScope.InstanceOnly)
                {
                    rel.Scope = RelationScope.InstanceOnly;
                    rel.RecurringRuleId = null;
                }
            }

            foreach (var esc in Escalations)
            {
                esc.IsRecurring = false;
            }

            if (!wasManual)
            {
                ScheduledDate = null;
                Task.ScheduledDate = null;
            }
        }
    }

    public void AddTag(Tag tag) => _labels.AddTag(tag);
    public void RemoveTag(Tag? tag) => _labels.RemoveTag(tag);
    public void AddCondition(ExternalCondition condition) => _labels.AddCondition(condition);
    public void RemoveCondition(ExternalCondition? condition) => _labels.RemoveCondition(condition);
    public void SetConditionRequirement(int conditionId, bool requireActive) => _labels.SetConditionRequirement(conditionId, requireActive);
    public void RefreshSuggestedTags() => _labels.RefreshSuggestedTags();
    public void RefreshSuggestedConditions() => _labels.RefreshSuggestedConditions();

    public void SetSubtasks(List<SubtaskDto>? subtasks)
    {
        Subtasks = subtasks ?? [];
    }

    public void RemoveRelation(RelationDto? relation)
    {
        if (relation == null) return;

        if (relation.Id is > 0)
        {
            var relationId = relation.Id.Value;
            if (!_relationsToRemove.Contains(relationId))
            {
                _relationsToRemove.Add(relationId);
            }
            Relations.RemoveAll(r => r.Id == relationId);
        }
        else
        {
            Relations.Remove(relation);
        }
    }

    public TaskSaveAnalysis AnalyzeBeforeSave()
    {
        var evaluation = TaskSaveAnalyzer.Evaluate(
            Task, _originalTask, ScheduledDate, Priorities, Escalations, Relations, Subtasks, taskRepo);
        return new TaskSaveAnalysis(evaluation.ValidationErrors, evaluation.Confirmations);
    }

    public TaskSaveResult Save(TaskSaveConfirmations? confirmations = null)
    {
        confirmations ??= TaskSaveConfirmations.None;

        var evaluation = TaskSaveAnalyzer.Evaluate(
            Task, _originalTask, ScheduledDate, Priorities, Escalations, Relations, Subtasks, taskRepo);

        if (evaluation.RedundantEscalations.Count > 0 && !confirmations.RemoveRedundantUnappliedEscalations)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение удаления неактуальных повышений приоритета");
        }

        if (evaluation.IsDateNewlySetToPast && !confirmations.CompleteRetroactively)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение завершения задачи датой в прошлом");
        }

        if (evaluation.BlockersToElevate.Count > 0 && !confirmations.ElevateBlockerPriorities)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение повышения приоритета блокирующих задач");
        }

        if (evaluation.ValidationErrors.Count > 0)
        {
            return new TaskSaveResult(
                Success: false,
                ValidationErrors: evaluation.ValidationErrors);
        }

        try
        {
            _labels.PersistDraftLabelsAndAssignToTask(Task);
            Task.EstimatedMinutes = EstimatedTimeConverter.ToMinutes(EstimatedValue, TimeFormat);
            TaskEditorDraftMapper.NormalizeRecurrenceAndStatusForSave(Task);

            var priorityChanged = TaskEditorDraftMapper.PriorityChanged(_originalTask, Task);
            if (priorityChanged)
            {
                Task.BasePriorityId = Task.PriorityId;
            }

            var existingTracked = IsEdit && _existingSource is { Id: > 0 }
                ? taskRepo.GetById(_existingSource.Id)
                : null;

            Task.Subtasks = TaskEditorDraftMapper.MapSubtasksToEntities(Subtasks, existingTracked);

            var (outgoingRelations, incomingRelations) = RelationModule.SyncRelationsToTask(Relations, Task, existingTracked);
            Task.Relations = outgoingRelations;
            Task.InverseRelations = incomingRelations;

            Task.PriorityEscalations = EscalationModule.SyncEscalationsToTask(
                evaluation.EffectiveEscalations,
                Task,
                existingTracked ?? _existingSource,
                Priorities);

            if (IsEdit)
            {
                taskRepo.Update(Task);
            }
            else
            {
                taskRepo.Add(Task);
            }

            Escalations = evaluation.EffectiveEscalations;

            List<string> warnings = [];
            var hadRemovedRelations = _relationsToRemove.Count > 0;
            if (hadRemovedRelations)
            {
                foreach (var relId in _relationsToRemove.ToList())
                {
                    try
                    {
                        taskRepo.DeleteRelation(relId);
                        _relationsToRemove.Remove(relId);
                    }
                    catch (Exception ex)
                    {
                        warnings.Add($"Не удалось удалить связь (id={relId}): {ex.Message}");
                    }
                }
            }

            _labels.FlushPendingUsage();

            var completedRetroactively = evaluation.IsDateNewlySetToPast && confirmations.CompleteRetroactively;
            if (completedRetroactively)
            {
                taskRepo.CompleteTask(Task.Id, ScheduledDate!.Value.Date);
            }

            var relationsChanged = hadRemovedRelations
                || TaskEditorDraftMapper.RelationsChanged(_relationsToRemove, Relations, _initialRelationSnapshot);
            var shouldRecalculate = TaskEditorDraftMapper.ShouldRecalculate(_originalTask, Task);

            if (!_openedFromOverduePanel)
            {
                taskRepo.NormalizeTaskDateSources();
            }

            if (Task.Id > 0)
            {
                var reloaded = taskRepo.GetById(Task.Id);
                if (reloaded != null) Task = reloaded;
            }

            if (!_openedFromOverduePanel && _settings?.AutoDistributeEnabled == true && shouldRecalculate)
            {
                plannerService.RecalculateAll(_settings);
            }
            else if (relationsChanged || completedRetroactively || priorityChanged)
            {
                if (priorityChanged || relationsChanged)
                {
                    plannerService.ActualizePriorities();
                }

                if (relationsChanged || completedRetroactively)
                {
                    plannerService.UpdateBlockedStatuses();
                }
            }

            notificationService.NotifyTasksChanged();

            var wasEdit = IsEdit;
            IsEdit = true;
            _existingSource = Task;
            _originalTask = new TaskItem(Task);
            _wasRecurring = Task.IsRecurring;
            _relationsToRemove.Clear();
            _initialRelationSnapshot = TaskEditorDraftMapper.BuildRelationSnapshot(Relations);
            _initialDirtySignature = BuildDirtySignature();

            return new TaskSaveResult(
                Success: true,
                SavedTask: Task,
                IsEdit: wasEdit,
                CompletedRetroactively: completedRetroactively,
                Warnings: warnings);
        }
        catch (Exception ex)
        {
            return new TaskSaveResult(Success: false, ErrorMessage: ex.Message);
        }
    }

    private void LoadExistingTaskData(TaskItem source)
    {
        _labels.LoadFromTask(source);
        Subtasks = TaskEditorDraftMapper.MapSubtasksToDto(source);
        Relations = TaskEditorDraftMapper.MapRelationsToDto(source);
        _initialRelationSnapshot = TaskEditorDraftMapper.BuildRelationSnapshot(Relations);
        Escalations = TaskEditorDraftMapper.MapEscalationsToDto(source);
    }

    private string BuildDirtySignature()
    {
        var tagsPart = string.Join(",", SelectedTags
            .OrderBy(t => t.Id)
            .ThenBy(t => t.Name, StringComparer.Ordinal)
            .Select(t => $"{t.Id}:{t.Name}"));

        var conditionsPart = string.Join(",", SelectedConditions
            .OrderBy(c => c.Id)
            .ThenBy(c => c.Name, StringComparer.Ordinal)
            .Select(c => $"{c.Id}:{c.Name}:{ConditionRequirements.GetValueOrDefault(c.Id, true)}"));

        var subtasksPart = string.Join("|", Subtasks
            .Select(s => $"{s.Id}:{s.IsDeleted}:{s.Title}:{s.Description}:{s.HideUnderSpoiler}:{s.IsFavorite}:{s.Interest}:{s.Complexity}:{s.EstimatedMinutes}:{s.Status}:{s.IsAutoIrrelevant}"));

        var relationsPart = string.Join("|", Relations
            .Where(r => r.TargetTask != null)
            .Select(r => $"{r.Id}:{r.Type}:{r.TargetTask!.Id}:{r.Scope}")
            .OrderBy(x => x, StringComparer.Ordinal));

        var removedRelationsPart = string.Join(",", _relationsToRemove.OrderBy(id => id));

        var escalationsPart = string.Join("|", Escalations
            .Select(e => $"{e.Id}:{e.TargetPriorityId}:{e.EscalationDate?.Ticks}:{e.IsApplied}:{e.IsRecurring}"));

        return string.Join("\u001f",
            Task.Title ?? string.Empty,
            Task.Description ?? string.Empty,
            Task.IsFavorite,
            Task.HideUnderSpoiler,
            ScheduledDate?.Ticks,
            Task.PriorityId,
            Task.Interest,
            Task.Complexity,
            EstimatedValue,
            TimeFormat,
            Task.IsSnoozeActive,
            Task.SnoozedUntilDate?.Ticks,
            Task.IsRecurring,
            Task.RecurrenceType,
            Task.RecurrenceUnit,
            Task.RecurrenceInterval,
            Task.RecurrenceWeekDays,
            Task.RecurrenceMonth,
            Task.RecurrenceDay,
            tagsPart,
            conditionsPart,
            subtasksPart,
            relationsPart,
            removedRelationsPart,
            escalationsPart);
    }
}
