using FlowFocus.Blazor.EditDialogContents;
using FlowFocus.Blazor.EditDialogContents.Validators;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.AspNetCore.Components;
using MudBlazor;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;
using SubtaskDto = FlowFocus.Blazor.EditDialogContents.SubtaskDto;

namespace FlowFocus.Blazor.Dialogs;

public partial class TaskEditDialog
{
    [Inject] public ITaskRepository TaskRepo { get; set; } = null!;
    [Inject] public ISettingsRepository SettingsRepo { get; set; } = null!;
    [Inject] public IPriorityRepository PriorityRepo { get; set; } = null!;
    [Inject] public ITagRepository TagRepo { get; set; } = null!;
    [Inject] public IExternalConditionRepository ConditionRepo { get; set; } = null!;
    [Inject] public ITagSessionService TagSessionService { get; set; } = null!;
    [Inject] public IPlannerService PlannerService { get; set; } = null!;
    [Inject] public INotificationService NotificationService { get; set; } = null!;
    [Inject] public ISnackbar Snackbar { get; set; } = null!;
    [Inject] public IDialogService DialogService { get; set; } = null!;

    [CascadingParameter] IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter] public TaskItem? ExistingTask { get; set; }

    [Parameter] public string? InitialTitle { get; set; }

    private bool _isFormValid;
    private TaskItem _task = new();
    private TaskItem? _originalTask; // Для отслеживания изменений
    // Local mirror of the scheduled date; changes via the date picker set DateSource explicitly
    private DateTime? _scheduledDate;
    private List<PriorityLevel> _priorities = [];
    private List<Tag> _suggestedTags = [];
    private List<Tag> _selectedTags = [];
    private HashSet<int> _selectedTagIds = [];
    private List<ExternalCondition> _selectedConditions = [];
    private HashSet<int> _selectedConditionIds = [];
    private Dictionary<int, bool> _conditionRequirements = [];
    // Исходные id тегов при открытии диалога — нужны для расчёта удалённых тегов при сохранении
    private HashSet<int> _originalTagIds = [];
    private List<SubtaskDto> _subtasks = [];
    private List<RelationDto> _relations = [];
    private readonly List<EscalationDto> _escalations = [];
    private List<TaskItem> _availableTasks = [];
    private UserSettings? _settings;

    private int? _estimatedValue;
    private TimeFormat _timeFormat = TimeFormat.Minutes;

    private bool IsEdit => ExistingTask != null;

    // Список id связей, помеченных для удаления при сохранении
    private readonly List<int> _relationsToRemove = [];

    // Отслеживаем переход в состояние повторяющейся задачи
    private bool _wasRecurring;

    protected override async Task OnInitializedAsync()
    {
        _settings = SettingsRepo.GetUserSettings();
        _priorities = PriorityRepo.GetAllOrdered();
        _availableTasks = TaskRepo.GetTasksForAutocomplete();

        if (ExistingTask != null)
        {
            var source = ExistingTask;
            if (ExistingTask is { Id: > 0 })
            {
                var repoVersion = TaskRepo.GetById(ExistingTask.Id);
                if (repoVersion != null) source = repoVersion;
            }

            _task = new(source);
            _originalTask = new(source); // Сохраняем оригинал для сравнения
            LoadExistingTaskData();

            // If editing existing task, and it has no user priority set, apply default from settings
            _task.PriorityId ??= _settings?.DefaultPriorityId;
        }
        else
        {
            _task = new()
            {
                Title = InitialTitle ?? string.Empty,
                Status = TaskStatus.Planned,
                CreatedDate = DateTime.UtcNow,
                PriorityId = _settings?.DefaultPriorityId
            };
            _originalTask = null;
            StateHasChanged();
        }

        // Синхронизируем локальное зеркало даты: в поле ввода отображается только Manual дата.
        // Задачи с AutoFixed и AutoFlexible отображаются с плейсхолдером "Автоматически" (_scheduledDate = null).
        _scheduledDate = _task.DateSource == DateSource.Manual ? _task.ScheduledDate : null;

        // Конвертируем время
        if (_task.EstimatedMinutes != null)
        {
            if (_task.EstimatedMinutes >= 60 && _task.EstimatedMinutes % 60 == 0)
            {
                _estimatedValue = _task.EstimatedMinutes / 60;
                _timeFormat = TimeFormat.Hours;
            }
            else
            {
                _estimatedValue = _task.EstimatedMinutes;
                _timeFormat = TimeFormat.Minutes;
            }
        }

        // Инициализируем флаг отслеживания повторяемости
        _wasRecurring = _task.IsRecurring;

        // Обновим предлагаемые теги и условия с учётом уже выбранных
        await RefreshSuggestedTags();
        await RefreshSuggestedConditions();
    }

    private void LoadExistingTaskData()
    {   
        var source = ExistingTask;
        if (ExistingTask is { Id: > 0 })
        {
            var repoVersion = TaskRepo.GetById(ExistingTask.Id);
            if (repoVersion != null) source = repoVersion;
        }

        if (source != null && source.Tags.Any())
        {
            _selectedTags = source.Tags.Select(tt => tt.Tag).Where(t => t != null).ToList();
            _selectedTagIds = _selectedTags.Select(t => t.Id).ToHashSet();
            _originalTagIds = new(_selectedTagIds);
        }
        else
        {
            _selectedTags = [];
            _selectedTagIds = [];
            _originalTagIds = [];
        }

        if (source != null && source.Conditions.Any())
        {
            _selectedConditions = source.Conditions.Select(tc => tc.Condition).Where(c => c != null).ToList();
            _selectedConditionIds = _selectedConditions.Select(c => c.Id).ToHashSet();
            _conditionRequirements = source.Conditions
                .Where(tc => tc.Condition != null)
                .GroupBy(tc => tc.ConditionId)
                .ToDictionary(g => g.Key, g => g.First().RequireActive);
        }
        else
        {
            _selectedConditions = [];
            _selectedConditionIds = [];
            _conditionRequirements = [];
        }

        _subtasks = (source?.Subtasks ?? []).Select((s, i) => new SubtaskDto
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

        var outgoing = (source?.Relations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type,
            TargetTask = r.TargetTask
        });

        var incoming = (source?.InverseRelations ?? []).Select(r => new RelationDto
        {
            Id = r.Id,
            Type = r.Type == RelationType.Blocks ? RelationType.BlockedBy : r.Type,
            TargetTask = r.SourceTask
        });

        _relations = outgoing.Concat(incoming)
            .Where(r => r.TargetTask != null)
            .GroupBy(r => new { r.TargetTask!.Id, r.Type })
            .Select(g => g.First())
            .ToList();

        _escalations.Clear();
        if (source?.PriorityEscalations == null) return;
        foreach (var pe in source.PriorityEscalations)
        {
            _escalations.Add(new()
            {
                Id = pe.Id,
                TargetPriorityId = pe.TargetPriorityId,
                EscalationDate = pe.EscalationDate,
                IsApplied = pe.IsApplied
            });
        }
    }

    private bool ShouldShowEscalationTable
    {
        get
        {
            var highestPriority = _priorities.FirstOrDefault();
            if (highestPriority == null) return false;

            return _task.PriorityId == null || _task.PriorityId != highestPriority.Id || _escalations.Count > 0;
        }
    }

    private async Task AddTag(Tag tag)
    {
        if (!_selectedTagIds.Contains(tag.Id))
        {
            _selectedTags.Add(tag);
            _selectedTagIds.Add(tag.Id);
        }

        TagSessionService.MarkTagUsed(tag);
        await RefreshSuggestedTags();
    }

    private async Task AddCondition(ExternalCondition condition)
    {
        if (!_selectedConditionIds.Contains(condition.Id))
        {
            _selectedConditions.Add(condition);
            _selectedConditionIds.Add(condition.Id);
        }

        _conditionRequirements.TryAdd(condition.Id, true);
        TagSessionService.MarkConditionUsed(condition);
        await RefreshSuggestedConditions();
    }

    private async Task RemoveCondition(ExternalCondition condition)
    {
        _conditionRequirements.Remove(condition.Id);
        await RefreshSuggestedConditions();
        await InvokeAsync(StateHasChanged);
    }

    private Task OnConditionRequirementChanged((int ConditionId, bool RequireActive) change)
    {
        _conditionRequirements[change.ConditionId] = change.RequireActive;
        return InvokeAsync(StateHasChanged);
    }

    private void RemoveTag(Tag tag)
    {
        if (tag == null) return;
        _selectedTags.RemoveAll(t => t.Id == tag.Id);
        _selectedTagIds.Remove(tag.Id);
    }

    private async Task OnSubtasksChanged(List<SubtaskDto> newSubtasks)
    {
        _subtasks = newSubtasks ?? [];
        await InvokeAsync(StateHasChanged);
    }

    private async Task OnRelationRemoveRequested(RelationDto? relation)
    {
        if (relation == null)
            return;

        if (relation.Id is > 0)
        {
            await RemoveRelationById(relation.Id);
        }
        else
        {
            _relations.Remove(relation);
            await InvokeAsync(StateHasChanged);
        }
    }

    private async Task RemoveRelationById(int? relationId)
    {
        if (relationId is null || relationId <= 0)
        {
            return;
        }

        if (!_relationsToRemove.Contains(relationId.Value)) _relationsToRemove.Add(relationId.Value);
        _relations.RemoveAll(r => r.Id == relationId);

        try
        {
            TaskRepo.DeleteRelation(relationId.Value);
            PlannerService.UpdateBlockedStatuses();
            NotificationService.NotifyTasksChanged();
        }
        catch
        {
        }

        await InvokeAsync(StateHasChanged);
    }

    protected override void OnAfterRender(bool firstRender)
    {
        if (_wasRecurring != _task.IsRecurring)
        {
            _wasRecurring = _task.IsRecurring;
            if (_wasRecurring)
            {
                foreach (var r in _relations.Where(r => r.Id is > 0).ToList().Where(r => !_relationsToRemove.Contains(r.Id.Value)))
                {
                    _relationsToRemove.Add(r.Id.Value);
                }
                _relations.Clear();

                InvokeAsync(StateHasChanged);
            }
        }

        base.OnAfterRender(firstRender);
    }

    private async Task SaveTask()
    {
        try
        {
            if (_task.IsRecurring)
            {
                var recurringUnappliedEscalations = _escalations.Where(e => !e.IsApplied).ToList();
                if (recurringUnappliedEscalations.Count > 0)
                {
                    var confirmed = await DialogService.ShowMessageBox(
                        "Удаление повышений приоритета",
                        "Для повторяющихся задач автоматическое повышение приоритета не применяется. Неприменённые правила будут удалены. Продолжить?",
                        yesText: "Продолжить",
                        cancelText: "Отмена");

                    if (confirmed != true)
                    {
                        return;
                    }

                    _escalations.RemoveAll(e => !e.IsApplied);
                }
            }

            var currentPriorityOrder = _task.PriorityId.HasValue
                ? _priorities.FirstOrDefault(p => p.Id == _task.PriorityId)?.Order ?? 99
                : 99;

            var redundantUnappliedEscalations = _escalations
                .Where(e => !e.IsApplied)
                .Where(e =>
                {
                    var targetOrder = _priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Order ?? 99;
                    return targetOrder >= currentPriorityOrder;
                })
                .ToList();

            if (redundantUnappliedEscalations.Count > 0)
            {
                var names = string.Join(", ", redundantUnappliedEscalations.Select(e =>
                    _priorities.FirstOrDefault(p => p.Id == e.TargetPriorityId)?.Name ?? $"Id {e.TargetPriorityId}"));

                var confirmed = await DialogService.ShowMessageBox(
                    "Удаление неактуальных повышений",
                    $"Выбранный приоритет делает следующие запланированные повышения неактуальными: {names}. Они будут бесследно удалены. Продолжить?",
                    yesText: "Продолжить",
                    cancelText: "Отмена");

                if (confirmed != true)
                {
                    return;
                }

                _escalations.RemoveAll(e => redundantUnappliedEscalations.Contains(e));
            }

            var validationErrors = ValidateTask();
            if (validationErrors.Any())
            {
                foreach (var error in validationErrors)
                {
                    Snackbar.Add(error, Severity.Warning);
                }

                return;
            }

            var shouldCompleteRetroactively = false;
            var isDateNewlySetToPast = _task.Status != TaskStatus.Completed
                && _scheduledDate.HasValue
                && TodoDay.Today.IsOverdue(_scheduledDate)
                && (_originalTask == null 
                    || _originalTask.ScheduledDate != _scheduledDate 
                    || _originalTask.DateSource != _task.DateSource);

            if (isDateNewlySetToPast)
            {
                var confirmed = await DialogService.ShowMessageBox(
                    "Завершение задачи",
                    $"Указана дата в прошлом ({_scheduledDate!.Value:dd.MM.yyyy}). Завершить задачу этой датой?",
                    yesText: "Да, завершить",
                    cancelText: "Отмена");

                if (confirmed != true)
                {
                    return;
                }

                shouldCompleteRetroactively = true;
            }

            _task.EstimatedMinutes = _timeFormat switch
            {
                TimeFormat.Hours => _estimatedValue * 60,
                _ => _estimatedValue
            };

            if (_task.IsRecurring)
            {
                if (_task.RecurrenceType == RecurrenceType.None)
                {
                    _task.RecurrenceType = RecurrenceType.EveryN;
                    _task.RecurrenceUnit = RecurrenceUnit.Days;
                    _task.RecurrenceInterval = 1;
                }

                if (_task.DateSource != DateSource.Manual)
                {
                    _task.DateSource = DateSource.AutoFixed;
                }
            }
            else
            {
                _task.ResetRecurrence();
            }

            if (_task.Status == TaskStatus.NotConfigured)
            {
                _task.Status = TaskStatus.Planned;
            }

            _task.Tags = _selectedTags.Select(tag => new TaskTag
            {
                TagId = tag.Id,
            }).ToList();

            _task.Conditions = _selectedConditions.Select(cond => new TaskCondition
            {
                ConditionId = cond.Id,
                RequireActive = _conditionRequirements.GetValueOrDefault(cond.Id, true)
            }).ToList();

            var existingTracked = ExistingTask is { Id: > 0 } ? TaskRepo.GetById(ExistingTask.Id) : null;

            _task.Subtasks = _subtasks
                .Where(s => !s.IsDeleted)
                .Select((dto, index) =>
                {
                    var si = new SubtaskItem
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

            if (_task.IsRecurring)
            {
                if (ExistingTask is { Id: > 0 })
                {
                    var existing = TaskRepo.GetById(ExistingTask.Id);
                    if (existing?.Relations != null)
                    {
                        foreach (var rel in existing.Relations.Where(rel => !_relationsToRemove.Contains(rel.Id)))
                        {
                            _relationsToRemove.Add(rel.Id);
                        }
                    }
                }
                _relations.Clear();
            }

            var relationsToRecurringTargets = _relations.Where(r => r.TargetTask is { IsRecurring: true }).ToList();
            if (relationsToRecurringTargets.Any())
            {
                var titles = relationsToRecurringTargets.Select(r => r.TargetTask!.Title).Where(t => !string.IsNullOrWhiteSpace(t)).Take(5).ToList();
                var message = titles.Any() ? $"Связи с повторяющимися задачами удалены: {string.Join(", ", titles)}" : "Некоторые связи с повторяющимися задачами удалены";
                Snackbar.Add(message, Severity.Warning);
                _relations.RemoveAll(r => r.TargetTask is { IsRecurring: true });
            }

            var (outgoingRelations, incomingRelations) = RelationModule.SyncRelationsToTask(_relations, _task, existingTracked);
            _task.Relations = outgoingRelations;
            _task.InverseRelations = incomingRelations;

            var hadRemovedRelations = _relationsToRemove.Count > 0;
            if (hadRemovedRelations)
            {
                foreach (var relId in _relationsToRemove.ToList())
                {
                    try
                    {
                        TaskRepo.DeleteRelation(relId);
                    }
                    catch (Exception ex)
                    {
                        Snackbar.Add($"Не удалось удалить связь (id={relId}): {ex.Message}", Severity.Error);
                    }
                }
                _relationsToRemove.Clear();
            }

            _task.PriorityEscalations = EscalationModule.SyncEscalationsToTask(_escalations, _task, ExistingTask, _priorities);

            if (IsEdit)
            {
                TaskRepo.Update(_task);
            }
            else
            {
                TaskRepo.Add(_task);
            }

            if (shouldCompleteRetroactively)
            {
                TaskRepo.CompleteTask(_task.Id, _scheduledDate!.Value.Date);
                Snackbar.Add(IsEdit ? "Задача обновлена и завершена" : "Задача создана и завершена", Severity.Success);
            }
            else
            {
                Snackbar.Add(IsEdit ? "Задача обновлена" : "Задача создана", Severity.Success);
            }

            TaskRepo.NormalizeTaskDateSources();

            if (_task.Id > 0)
            {
                var reloaded = TaskRepo.GetById(_task.Id);
                if (reloaded != null) _task = reloaded;
            }

            if (_settings?.AutoDistributeEnabled == true && ShouldRecalculate())
            {
                await InvokeAsync(() =>
                {
                    PlannerService.RecalculateAll(_settings);
                    return Task.CompletedTask;
                });
            }
            else if (hadRemovedRelations || RelationsChanged() || shouldCompleteRetroactively || PriorityChanged())
            {
                await InvokeAsync(() =>
                {
                    if (PriorityChanged() || hadRemovedRelations || RelationsChanged())
                    {
                        PlannerService.ActualizePriorities();
                    }

                    if (hadRemovedRelations || RelationsChanged() || shouldCompleteRetroactively)
                    {
                        PlannerService.UpdateBlockedStatuses();
                    }

                    return Task.CompletedTask;
                });
            }

            await InvokeAsync(() =>
            {
                NotificationService.NotifyTasksChanged();
                MudDialog.Close(DialogResult.Ok(_task));
                return Task.CompletedTask;
            });
        }
        catch (Exception ex)
        {
            Snackbar.Add(ex.Message, Severity.Error);
        }
    }

    private void Cancel()
    {
        MudDialog.Cancel();
    }

    private void OnScheduledDateChanged(DateTime? value)
    {
        _scheduledDate = value;
        _task.ScheduledDate = value;
        _task.DateSource = value.HasValue 
            ? DateSource.Manual 
            : (_task.IsRecurring ? DateSource.AutoFixed : DateSource.AutoFlexible);
    }

    private async Task OnRecurringChanged(bool isRecurring)
    {
        _task.IsRecurring = isRecurring;
        if (isRecurring)
        {
            if (_task.DateSource != DateSource.Manual)
            {
                _task.DateSource = DateSource.AutoFixed;
                _scheduledDate = null;
                _task.ScheduledDate = null;
            }
        }
        else
        {
            var wasManual = _task.DateSource == DateSource.Manual;
            _task.ResetRecurrence();
            if (!wasManual)
            {
                _scheduledDate = null;
                _task.ScheduledDate = null;
            }
        }
        await InvokeAsync(StateHasChanged);
    }

    private List<string> ValidateTask()
    {
        List<string> errors = [];
        if (string.IsNullOrWhiteSpace(_task.Title)) errors.Add("Название обязательно");

        if (_task.IsRecurring && _task.DateSource != DateSource.Manual)
        {
            _task.DateSource = DateSource.AutoFixed;
        }

        var escalationValidation = TaskEditValidator.ValidateEscalations(_escalations, _task, _priorities);
        if (!escalationValidation.IsValid) errors.AddRange(escalationValidation.Errors);

        var relationValidation = TaskEditValidator.ValidateRelations(_relations, _task, _priorities);
        if (!relationValidation.IsValid) errors.AddRange(relationValidation.Errors);

        var subtaskValidation = TaskEditValidator.ValidateSubtasks(_task, _subtasks, _priorities, TaskRepo);
        if (!subtaskValidation.IsValid) errors.AddRange(subtaskValidation.Errors);

        return errors;
    }

    private bool ShouldRecalculate()
    {
        try
        {
            if (_originalTask == null) return true;
            if (_originalTask.PriorityId != _task.PriorityId) return true;
            if (_originalTask.ScheduledDate != _task.ScheduledDate) return true;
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
            return _originalTask == null || _originalTask.PriorityId != _task.PriorityId;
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
            var hadRemovedRelations = _relationsToRemove.Count > 0;
            if (hadRemovedRelations) return true;
            var originalCount = (_originalTask?.Relations?.Count ?? 0) + (_originalTask?.InverseRelations?.Count ?? 0);
            if (_relations.Count != originalCount) return true;
        }
        catch
        {
            return true;
        }
        return false;
    }

    private List<ExternalCondition> _suggestedConditions = [];

    private async Task RefreshSuggestedTags()
    {
        var allSuggested = TagSessionService.GetSuggestedTags(10) ?? [];
        _suggestedTags = allSuggested.Where(t => !_selectedTagIds.Contains(t.Id)).Take(5).ToList();

        if (_suggestedTags.Count < 5)
        {
            var popular = TagRepo.GetPopularTags(10);
            foreach (var tag in popular.Where(tag => !_selectedTagIds.Contains(tag.Id) && _suggestedTags.All(t => t.Id != tag.Id)))
            {
                if (_suggestedTags.Count >= 5) break;
                _suggestedTags.Add(tag);
            }
        }

        await InvokeAsync(StateHasChanged);
    }

    private async Task RefreshSuggestedConditions()
    {
        var allSuggested = TagSessionService.GetSuggestedConditions(10) ?? [];
        _suggestedConditions = allSuggested.Where(c => !_selectedConditionIds.Contains(c.Id)).Take(5).ToList();

        if (_suggestedConditions.Count < 5)
        {
            var popular = ConditionRepo.GetPopularConditions(10);

            foreach (var cond in popular.Where(c => !_selectedConditionIds.Contains(c.Id) && _suggestedConditions.All(s => s.Id != c.Id)))
            {
                if (_suggestedConditions.Count >= 5) break;
                _suggestedConditions.Add(cond);
            }
        }

        await InvokeAsync(StateHasChanged);
    }
}
