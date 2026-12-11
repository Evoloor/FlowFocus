using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Editor.Validators;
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
    public TaskItem Task { get; private set; } = new();
    public DateTime? ScheduledDate { get; private set; }
    public int? EstimatedValue { get; set; }
    public TimeFormat TimeFormat { get; set; } = TimeFormat.Minutes;
    public bool IsEdit { get; private set; }

    public List<PriorityLevel> Priorities { get; private set; } = [];
    public List<TaskItem> AvailableTasks { get; private set; } = [];
    public List<Tag> SuggestedTags { get; private set; } = [];
    public List<Tag> SelectedTags { get; private set; } = [];
    public HashSet<int> SelectedTagIds { get; private set; } = [];
    public List<ExternalCondition> SuggestedConditions { get; private set; } = [];
    public List<ExternalCondition> SelectedConditions { get; private set; } = [];
    public HashSet<int> SelectedConditionIds { get; private set; } = [];
    public Dictionary<int, bool> ConditionRequirements { get; private set; } = [];
    public List<SubtaskDto> Subtasks { get; private set; } = [];
    public List<RelationDto> Relations { get; private set; } = [];
    public List<EscalationDto> Escalations { get; private set; } = [];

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
    private readonly List<Tag> _pendingUsedTags = [];
    private readonly List<ExternalCondition> _pendingUsedConditions = [];
    private List<RelationDto>? _relationsBackupBeforeRecurring;
    private List<int>? _removedRelationIdsByRecurring;
    private List<(int? Id, RelationType Type, int TargetTaskId, RelationScope Scope)> _initialRelationSnapshot = [];
    private bool _wasRecurring;

    public void Initialize(TaskItem? existingTask = null, string? initialTitle = null)
    {
        _settings = settingsRepo.GetUserSettings();
        Priorities = priorityRepo.GetAllOrdered();
        AvailableTasks = taskRepo.GetTasksForAutocomplete();
        _relationsToRemove.Clear();
        _pendingUsedTags.Clear();
        _pendingUsedConditions.Clear();
        _relationsBackupBeforeRecurring = null;
        _removedRelationIdsByRecurring = null;
        _initialRelationSnapshot = [];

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

            SelectedTags = [];
            SelectedTagIds = [];
            SelectedConditions = [];
            SelectedConditionIds = [];
            ConditionRequirements = [];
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
    }

    public void SetScheduledDate(DateTime? value)
    {
        ScheduledDate = value;
        Task.ScheduledDate = value;
        Task.DateSource = value.HasValue
            ? DateSource.Manual
            : (Task.IsRecurring ? DateSource.AutoFixed : DateSource.AutoFlexible);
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
                _relationsBackupBeforeRecurring = Relations.ToList();
                _removedRelationIdsByRecurring = Relations
                    .Where(r => r.Id is > 0)
                    .Select(r => r.Id!.Value)
                    .Where(id => !_relationsToRemove.Contains(id))
                    .ToList();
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

    public void AddTag(Tag tag)
    {
        if (!SelectedTagIds.Contains(tag.Id))
        {
            SelectedTags.Add(tag);
            SelectedTagIds.Add(tag.Id);
        }

        if (_pendingUsedTags.All(t => t.Id != tag.Id))
        {
            _pendingUsedTags.Add(tag);
        }

        RefreshSuggestedTags();
    }

    public void RemoveTag(Tag? tag)
    {
        if (tag == null) return;

        SelectedTags.RemoveAll(t => t.Id == tag.Id);
        SelectedTagIds.Remove(tag.Id);
        _pendingUsedTags.RemoveAll(t => t.Id == tag.Id);
        RefreshSuggestedTags();
    }

    public void AddCondition(ExternalCondition condition)
    {
        if (!SelectedConditionIds.Contains(condition.Id))
        {
            SelectedConditions.Add(condition);
            SelectedConditionIds.Add(condition.Id);
        }

        ConditionRequirements.TryAdd(condition.Id, true);
        if (_pendingUsedConditions.All(c => c.Id != condition.Id))
        {
            _pendingUsedConditions.Add(condition);
        }

        RefreshSuggestedConditions();
    }

    public void RemoveCondition(ExternalCondition? condition)
    {
        if (condition == null) return;

        SelectedConditions.RemoveAll(c => c.Id == condition.Id);
        SelectedConditionIds.Remove(condition.Id);
        ConditionRequirements.Remove(condition.Id);
        _pendingUsedConditions.RemoveAll(c => c.Id == condition.Id);
        RefreshSuggestedConditions();
    }

    public void SetConditionRequirement(int conditionId, bool requireActive)
    {
        ConditionRequirements[conditionId] = requireActive;
    }

    public void RefreshSuggestedTags()
    {
        var allSuggested = tagSessionService.GetSuggestedTags(10) ?? [];
        SuggestedTags = allSuggested.Where(t => !SelectedTagIds.Contains(t.Id)).Take(5).ToList();

        if (SuggestedTags.Count < 5)
        {
            var popular = tagRepo.GetPopularTags(10) ?? [];
            foreach (var tag in popular.Where(t => !SelectedTagIds.Contains(t.Id) && SuggestedTags.All(s => s.Id != t.Id)))
            {
                if (SuggestedTags.Count >= 5) break;
                SuggestedTags.Add(tag);
            }
        }
    }

    public void RefreshSuggestedConditions()
    {
        var allSuggested = tagSessionService.GetSuggestedConditions(10) ?? [];
        SuggestedConditions = allSuggested.Where(c => !SelectedConditionIds.Contains(c.Id)).Take(5).ToList();

        if (SuggestedConditions.Count < 5)
        {
            var popular = conditionRepo.GetPopularConditions(10) ?? [];
            foreach (var cond in popular.Where(c => !SelectedConditionIds.Contains(c.Id) && SuggestedConditions.All(s => s.Id != c.Id)))
            {
                if (SuggestedConditions.Count >= 5) break;
                SuggestedConditions.Add(cond);
            }
        }
    }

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
        List<TaskSaveConfirmation> confirmations = [];

        var hasRecurringUnapplied = Task.IsRecurring && Escalations.Any(e => !e.IsApplied);
        if (hasRecurringUnapplied)
        {
            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.RemoveRecurringUnappliedEscalations,
                "Удаление повышений приоритета",
                "Для повторяющихся задач автоматическое повышение приоритета не применяется. Неприменённые правила будут удалены. Продолжить?",
                "Продолжить",
                "Отмена"));
        }

        var redundantEscalations = hasRecurringUnapplied ? [] : GetRedundantUnappliedEscalations();
        if (redundantEscalations.Count > 0)
        {
            var priorityNames = redundantEscalations
                .Select(e => Priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Name ?? $"Id {e.TargetPriorityId}")
                .ToList();
            var names = string.Join(", ", priorityNames);

            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations,
                "Удаление неактуальных повышений",
                $"Выбранный приоритет делает следующие запланированные повышения неактуальными: {names}. Они будут бесследно удалены. Продолжить?",
                "Продолжить",
                "Отмена",
                AffectedPriorityNames: priorityNames));
        }

        var effectiveEscalations = Escalations
            .Where(e => !(hasRecurringUnapplied && !e.IsApplied))
            .Where(e => !redundantEscalations.Contains(e))
            .ToList();

        var validationErrors = Validate(effectiveEscalations);

        if (IsDateNewlySetToPast())
        {
            confirmations.Add(new TaskSaveConfirmation(
                TaskSaveConfirmationKind.CompleteRetroactively,
                "Завершение задачи",
                $"Указана дата в прошлом ({ScheduledDate!.Value:dd.MM.yyyy}). Завершить задачу этой датой?",
                "Да, завершить",
                "Отмена",
                PastScheduledDate: ScheduledDate.Value));
        }

        return new TaskSaveAnalysis(validationErrors, confirmations);
    }

    public TaskSaveResult Save(TaskSaveConfirmations? confirmations = null)
    {
        confirmations ??= TaskSaveConfirmations.None;

        var hasRecurringUnapplied = Task.IsRecurring && Escalations.Any(e => !e.IsApplied);
        if (hasRecurringUnapplied && !confirmations.RemoveRecurringUnappliedEscalations)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение удаления неприменённых повышений приоритета");
        }

        var redundantEscalations = hasRecurringUnapplied ? [] : GetRedundantUnappliedEscalations();
        if (redundantEscalations.Count > 0 && !confirmations.RemoveRedundantUnappliedEscalations)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение удаления неактуальных повышений приоритета");
        }

        var isDateNewlySetToPast = IsDateNewlySetToPast();
        if (isDateNewlySetToPast && !confirmations.CompleteRetroactively)
        {
            return new TaskSaveResult(
                Success: false,
                ErrorMessage: "Требуется подтверждение завершения задачи датой в прошлом");
        }

        var effectiveEscalations = Escalations.ToList();
        if (hasRecurringUnapplied)
        {
            effectiveEscalations.RemoveAll(e => !e.IsApplied);
        }

        if (redundantEscalations.Count > 0)
        {
            effectiveEscalations.RemoveAll(e => redundantEscalations.Contains(e));
        }

        var validationErrors = Validate(effectiveEscalations);
        if (validationErrors.Count > 0)
        {
            return new TaskSaveResult(
                Success: false,
                ValidationErrors: validationErrors);
        }

        Escalations = effectiveEscalations;

        try
        {
            for (var i = 0; i < SelectedTags.Count; i++)
            {
                var tag = SelectedTags[i];
                if (tag.Id > 0) continue;

                var oldId = tag.Id;
                var persisted = tagRepo.GetOrCreate(tag.Name);
                SelectedTags[i] = persisted;
                SelectedTagIds.Remove(oldId);
                SelectedTagIds.Add(persisted.Id);

                var pendingIdx = _pendingUsedTags.FindIndex(t => t.Id == oldId);
                if (pendingIdx >= 0) _pendingUsedTags[pendingIdx] = persisted;
            }

            for (var i = 0; i < SelectedConditions.Count; i++)
            {
                var cond = SelectedConditions[i];
                if (cond.Id > 0) continue;

                var oldId = cond.Id;
                var persisted = conditionRepo.GetOrCreate(cond.Name);
                SelectedConditions[i] = persisted;
                SelectedConditionIds.Remove(oldId);
                SelectedConditionIds.Add(persisted.Id);

                if (ConditionRequirements.Remove(oldId, out var requireActive))
                {
                    ConditionRequirements.TryAdd(persisted.Id, requireActive);
                }

                var pendingIdx = _pendingUsedConditions.FindIndex(c => c.Id == oldId);
                if (pendingIdx >= 0) _pendingUsedConditions[pendingIdx] = persisted;
            }

            Task.EstimatedMinutes = EstimatedTimeConverter.ToMinutes(EstimatedValue, TimeFormat);

            if (Task.IsRecurring)
            {
                if (Task.RecurrenceType == RecurrenceType.None)
                {
                    Task.RecurrenceType = RecurrenceType.EveryN;
                    Task.RecurrenceUnit = RecurrenceUnit.Days;
                    Task.RecurrenceInterval = 1;
                }

                if (Task.DateSource != DateSource.Manual)
                {
                    Task.DateSource = DateSource.AutoFixed;
                }
            }
            else
            {
                Task.ResetRecurrence();
            }

            if (Task.Status == TaskStatus.NotConfigured)
            {
                Task.Status = TaskStatus.Planned;
            }

            var priorityChanged = PriorityChanged();
            if (priorityChanged)
            {
                Task.BasePriorityId = Task.PriorityId;
            }

            Task.Tags = SelectedTags
                .DistinctBy(t => t.Id)
                .Select(tag => new TaskTag
                {
                    TagId = tag.Id
                }).ToList();

            Task.Conditions = SelectedConditions
                .DistinctBy(c => c.Id)
                .Select(cond => new TaskCondition
                {
                    ConditionId = cond.Id,
                    RequireActive = ConditionRequirements.GetValueOrDefault(cond.Id, true)
                }).ToList();

            var existingTracked = IsEdit && _existingSource is { Id: > 0 }
                ? taskRepo.GetById(_existingSource.Id)
                : null;

            Task.Subtasks = Subtasks
                .Where(s => !s.IsDeleted)
                .Select((dto, index) =>
                {
                    SubtaskItem si = new()
                    {
                        Title = dto.Title,
                        Description = dto.Description,
                        HideUnderSpoiler = dto.HideUnderSpoiler,
                        IsFavorite = dto.IsFavorite,
                        Interest = dto.Interest,
                        Complexity = dto.Complexity,
                        EstimatedMinutes = dto.EstimatedMinutes,
                        SortOrder = index,
                        Status = dto.Status != 0 ? dto.Status : TaskStatus.Planned,
                        CompletedDate = dto.CompletedDate,
                        LastChangesOn = DateTime.UtcNow
                    };

                    if (dto.Id is > 0)
                    {
                        si.Id = dto.Id.Value;
                        var trackedSub = existingTracked?.Subtasks?.FirstOrDefault(st => st.Id == dto.Id.Value);
                        if (trackedSub != null)
                        {
                            si.CreatedDate = trackedSub.CreatedDate;
                            si.ParentTaskId = trackedSub.ParentTaskId;
                            si.Status = trackedSub.Status;
                            si.CompletedDate = trackedSub.CompletedDate;
                        }
                    }

                    return si;
                }).ToList();

            var (outgoingRelations, incomingRelations) = RelationModule.SyncRelationsToTask(Relations, Task, existingTracked);
            Task.Relations = outgoingRelations;
            Task.InverseRelations = incomingRelations;

            Task.PriorityEscalations = EscalationModule.SyncEscalationsToTask(
                Escalations,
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

            foreach (var tag in _pendingUsedTags.Where(t => t.Id > 0 && SelectedTagIds.Contains(t.Id)).DistinctBy(t => t.Id))
            {
                tagSessionService.MarkTagUsed(tag);
            }
            _pendingUsedTags.Clear();

            foreach (var cond in _pendingUsedConditions.Where(c => c.Id > 0 && SelectedConditionIds.Contains(c.Id)).DistinctBy(c => c.Id))
            {
                tagSessionService.MarkConditionUsed(cond);
            }
            _pendingUsedConditions.Clear();

            var completedRetroactively = isDateNewlySetToPast && confirmations.CompleteRetroactively;
            if (completedRetroactively)
            {
                taskRepo.CompleteTask(Task.Id, ScheduledDate!.Value.Date);
            }

            taskRepo.NormalizeTaskDateSources();

            var relationsChanged = hadRemovedRelations || RelationsChanged();
            var shouldRecalculate = ShouldRecalculate();

            if (Task.Id > 0)
            {
                var reloaded = taskRepo.GetById(Task.Id);
                if (reloaded != null) Task = reloaded;
            }

            if (_settings?.AutoDistributeEnabled == true && shouldRecalculate)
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

            return new TaskSaveResult(
                Success: true,
                SavedTask: Task,
                IsEdit: IsEdit,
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
        if (source.Tags.Any())
        {
            SelectedTags = source.Tags.Select(tt => tt.Tag).Where(t => t != null).ToList();
            SelectedTagIds = SelectedTags.Select(t => t.Id).ToHashSet();
        }
        else
        {
            SelectedTags = [];
            SelectedTagIds = [];
        }

        if (source.Conditions.Any())
        {
            SelectedConditions = source.Conditions.Select(tc => tc.Condition).Where(c => c != null).ToList();
            SelectedConditionIds = SelectedConditions.Select(c => c.Id).ToHashSet();
            ConditionRequirements = source.Conditions
                .Where(tc => tc.Condition != null)
                .GroupBy(tc => tc.ConditionId)
                .ToDictionary(g => g.Key, g => g.First().RequireActive);
        }
        else
        {
            SelectedConditions = [];
            SelectedConditionIds = [];
            ConditionRequirements = [];
        }

        Subtasks = (source.Subtasks ?? []).Select(s => new SubtaskDto
        {
            Id = s.Id,
            Title = s.Title,
            Description = s.Description,
            HideUnderSpoiler = s.HideUnderSpoiler,
            IsFavorite = s.IsFavorite,
            Interest = s.Interest,
            Complexity = s.Complexity,
            EstimatedMinutes = s.EstimatedMinutes,
            Status = s.Status,
            CompletedDate = s.CompletedDate
        }).ToList();

        var outgoing = (source.Relations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type,
            TargetTask = r.TargetTask,
            Scope = r.Scope,
            RecurringRuleId = r.RecurringRuleId
        });

        var incoming = (source.InverseRelations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type == RelationType.Blocks ? RelationType.BlockedBy : r.Type,
            TargetTask = r.SourceTask,
            Scope = r.Scope switch
            {
                RelationScope.SourceSeries => RelationScope.TargetSeries,
                RelationScope.TargetSeries => RelationScope.SourceSeries,
                _ => r.Scope
            },
            RecurringRuleId = r.RecurringRuleId
        });

        Relations = outgoing.Concat(incoming)
            .Where(r => r.TargetTask != null)
            .GroupBy(r => new { r.TargetTask!.Id, r.Type })
            .Select(g => g.First())
            .ToList();

        _initialRelationSnapshot = Relations
            .Select(r => (Id: r.Id, r.Type, TargetTaskId: r.TargetTask!.Id, r.Scope))
            .OrderBy(x => x.Id ?? int.MaxValue)
            .ThenBy(x => x.Type)
            .ThenBy(x => x.TargetTaskId)
            .ToList();

        Escalations = (source.PriorityEscalations ?? [])
            .Select(pe => new EscalationDto
            {
                Id = pe.Id,
                TargetPriorityId = pe.TargetPriorityId,
                EscalationDate = pe.EscalationDate,
                IsApplied = pe.IsApplied,
                IsRecurring = pe.IsRecurring
            })
            .ToList();
    }

    private List<EscalationDto> GetRedundantUnappliedEscalations()
    {
        var currentPriorityOrder = Task.PriorityId.HasValue
            ? Priorities.FirstOrDefault(p => p.Id == Task.PriorityId)?.Order ?? 99
            : 99;

        return Escalations
            .Where(e => !e.IsApplied)
            .Where(e =>
            {
                var targetOrder = Priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Order ?? 99;
                return targetOrder >= currentPriorityOrder;
            })
            .ToList();
    }

    private bool IsDateNewlySetToPast()
    {
        return Task.Status != TaskStatus.Completed
               && ScheduledDate.HasValue
               && TodoDay.Today.IsOverdue(ScheduledDate)
               && (_originalTask == null
                   || _originalTask.ScheduledDate != ScheduledDate
                   || _originalTask.DateSource != Task.DateSource);
    }

    private List<string> Validate(IEnumerable<EscalationDto> escalationsToValidate)
    {
        List<string> errors = [];
        if (string.IsNullOrWhiteSpace(Task.Title))
        {
            errors.Add("Название обязательно");
        }

        var escalationValidation = TaskEditValidator.ValidateEscalations(escalationsToValidate, Task, Priorities);
        if (!escalationValidation.IsValid) errors.AddRange(escalationValidation.Errors);

        var relationValidation = TaskEditValidator.ValidateRelations(
            Relations,
            Task,
            Priorities,
            taskRepo.GetRecurringRelationRules() ?? []);
        if (!relationValidation.IsValid) errors.AddRange(relationValidation.Errors);

        var subtaskValidation = TaskEditValidator.ValidateSubtasks(Task, Subtasks, Priorities, taskRepo);
        if (!subtaskValidation.IsValid) errors.AddRange(subtaskValidation.Errors);

        return errors;
    }

    private bool ShouldRecalculate()
    {
        try
        {
            if (_originalTask == null) return true;
            if (_originalTask.PriorityId != Task.PriorityId) return true;
            if (_originalTask.ScheduledDate != Task.ScheduledDate) return true;
        }
        catch
        {
            return true;
        }
        return false;
    }

    private bool PriorityChanged()
    {
        try
        {
            return _originalTask == null || _originalTask.PriorityId != Task.PriorityId;
        }
        catch
        {
            return true;
        }
    }

    private bool RelationsChanged()
    {
        try
        {
            if (_relationsToRemove.Count > 0) return true;

            var currentSnapshot = Relations
                .Where(r => r.TargetTask != null)
                .Select(r => (Id: r.Id, r.Type, TargetTaskId: r.TargetTask!.Id, r.Scope))
                .OrderBy(x => x.Id ?? int.MaxValue)
                .ThenBy(x => x.Type)
                .ThenBy(x => x.TargetTaskId)
                .ToList();

            return !currentSnapshot.SequenceEqual(_initialRelationSnapshot);
        }
        catch
        {
            return true;
        }
    }
}
