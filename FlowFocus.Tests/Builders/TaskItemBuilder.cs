using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Builders;

public class TaskItemBuilder : EntityBuilder<TaskItem, TaskItemBuilder>
{
    private string _title = "Test Task";
    private string? _description;
    private TaskStatus _status = TaskStatus.Planned;
    private bool _isFavorite;
    private bool _hideUnderSpoiler;
    private int? _priorityId;
    private int? _basePriorityId;
    private bool _hasExplicitBasePriority;
    private PriorityLevel? _priority;
    private int? _interest = 5;
    private int? _complexity = 10;
    private int? _estimatedMinutes = 30;
    private DateTime? _scheduledDate;
    private DateSource _dateSource = DateSource.AutoFlexible;
    private DateTime? _snoozedUntilDate;
    private bool _isSnoozeActive;
    private DateTime? _irrelevantDate;
    private DateTime? _completedDate;
    private DateTime _createdDate = DateTime.UtcNow;
    private bool _isRecurring;
    private RecurrenceType _recurrenceType = RecurrenceType.None;
    private RecurrenceUnit _recurrenceUnit = RecurrenceUnit.Days;
    private int? _recurrenceInterval;
    private int? _recurrenceWeekDays;
    private int? _recurrenceMonth;
    private int? _recurrenceDay;
    private int? _recurrenceSourceId;
    private readonly List<SubtaskItem> _subtasks = [];
    private readonly List<TaskRelation> _relations = [];
    private readonly List<TaskRelation> _inverseRelations = [];
    private readonly List<PriorityEscalation> _priorityEscalations = [];

    public TaskItemBuilder WithDescription(string? description)
    {
        _description = description;
        return this;
    }

    public TaskItemBuilder WithFavorite(bool isFavorite = true)
    {
        _isFavorite = isFavorite;
        return this;
    }

    public TaskItemBuilder WithHideUnderSpoiler(bool hide = true)
    {
        _hideUnderSpoiler = hide;
        return this;
    }

    public TaskItemBuilder WithRecurrenceSourceId(int? sourceId)
    {
        _recurrenceSourceId = sourceId;
        return this;
    }

    public TaskItemBuilder WithTitle(string title)
    {
        _title = title;
        return this;
    }

    public TaskItemBuilder WithStatus(TaskStatus status)
    {
        _status = status;
        return this;
    }

    public TaskItemBuilder WithPriority(PriorityLevel priority)
    {
        _priority = priority;
        _priorityId = priority.Id;
        if (!_hasExplicitBasePriority)
            _basePriorityId = priority.Id;
        return this;
    }

    public TaskItemBuilder WithPriorityId(int? priorityId)
    {
        _priorityId = priorityId;
        if (!_hasExplicitBasePriority)
            _basePriorityId = priorityId;
        return this;
    }

    public TaskItemBuilder WithBasePriorityId(int? basePriorityId)
    {
        _basePriorityId = basePriorityId;
        _hasExplicitBasePriority = true;
        return this;
    }

    public TaskItemBuilder WithInterest(int? interest)
    {
        _interest = interest;
        return this;
    }

    public TaskItemBuilder WithComplexity(int? complexity)
    {
        _complexity = complexity;
        return this;
    }

    public TaskItemBuilder WithEstimatedMinutes(int? minutes)
    {
        _estimatedMinutes = minutes;
        return this;
    }

    public TaskItemBuilder WithScheduledDate(DateTime? date, DateSource dateSource = DateSource.Manual)
    {
        _scheduledDate = date;
        _dateSource = dateSource;
        return this;
    }

    public TaskItemBuilder WithDateSource(DateSource source)
    {
        _dateSource = source;
        return this;
    }

    public TaskItemBuilder WithSnooze(DateTime? untilDate, bool isActive = true)
    {
        _snoozedUntilDate = untilDate;
        _isSnoozeActive = isActive;
        return this;
    }

    public TaskItemBuilder WithCompletedDate(DateTime? date)
    {
        _completedDate = date;
        if (date.HasValue)
        {
            _status = TaskStatus.Completed;
        }
        return this;
    }

    public TaskItemBuilder WithIrrelevantDate(DateTime? date)
    {
        _irrelevantDate = date;
        if (date.HasValue)
        {
            _status = TaskStatus.Irrelevant;
        }
        return this;
    }

    public TaskItemBuilder WithCreatedDate(DateTime date)
    {
        _createdDate = date;
        return this;
    }

    public TaskItemBuilder WithRecurrence(RecurrenceType type, int? interval = null, int? weekDays = null, RecurrenceUnit unit = RecurrenceUnit.Days)
    {
        _isRecurring = type != RecurrenceType.None;
        _recurrenceType = type;
        _recurrenceInterval = interval;
        _recurrenceWeekDays = weekDays;
        _recurrenceUnit = unit;
        return this;
    }

    public TaskItemBuilder WithDayOfYearRecurrence(int month, int day)
    {
        _isRecurring = true;
        _recurrenceType = RecurrenceType.DayOfYear;
        _recurrenceMonth = month;
        _recurrenceDay = day;
        return this;
    }

    public TaskItemBuilder WithSubtask(SubtaskItem subtask)
    {
        _subtasks.Add(subtask);
        return this;
    }

    public TaskItemBuilder WithRelation(TaskItem target, RelationType type = RelationType.Blocks, RelationScope scope = RelationScope.InstanceOnly)
    {
        _relations.Add(item: new()
        {
            SourceTaskId = Id,
            TargetTaskId = target.Id,
            TargetTask = target,
            Type = type,
            Scope = scope
        });
        return this;
    }

    public TaskItemBuilder WithInverseRelation(TaskItem source, RelationType type = RelationType.Blocks, RelationScope scope = RelationScope.InstanceOnly)
    {
        _inverseRelations.Add(item: new()
        {
            SourceTaskId = source.Id,
            SourceTask = source,
            TargetTaskId = Id,
            Type = type,
            Scope = scope
        });
        return this;
    }

    public TaskItemBuilder WithEscalation(int targetPriorityId, DateTime escalationDate, bool isRecurring = false)
    {
        _priorityEscalations.Add(item: new()
        {
            TaskId = Id,
            TargetPriorityId = targetPriorityId,
            EscalationDate = escalationDate,
            IsApplied = false,
            IsRecurring = isRecurring
        });
        return this;
    }

    public override TaskItem Build()
    {
        TaskItem item = new()
        {
            Id = Id,
            Title = _title,
            Description = _description,
            Status = _status,
            IsFavorite = _isFavorite,
            HideUnderSpoiler = _hideUnderSpoiler,
            PriorityId = _priorityId,
            BasePriorityId = _basePriorityId,
            Priority = _priority,
            Interest = _interest,
            Complexity = _complexity,
            EstimatedMinutes = _estimatedMinutes,
            ScheduledDate = _scheduledDate,
            DateSource = _dateSource,
            SnoozedUntilDate = _snoozedUntilDate,
            IsSnoozeActive = _isSnoozeActive,
            IrrelevantDate = _irrelevantDate,
            CompletedDate = _completedDate,
            CreatedDate = _createdDate,
            IsRecurring = _isRecurring,
            RecurrenceType = _recurrenceType,
            RecurrenceUnit = _recurrenceUnit,
            RecurrenceInterval = _recurrenceInterval,
            RecurrenceWeekDays = _recurrenceWeekDays,
            RecurrenceMonth = _recurrenceMonth,
            RecurrenceDay = _recurrenceDay,
            RecurrenceSourceId = _recurrenceSourceId,
            Subtasks = [.. _subtasks],
            Relations = [.. _relations],
            InverseRelations = [.. _inverseRelations],
            PriorityEscalations = [.. _priorityEscalations],
            LastChangesOn = DateTime.UtcNow
        };

        foreach (var subtask in item.Subtasks)
        {
            subtask.ParentTaskId = item.Id;
            subtask.ParentTask = item;
        }

        return item;
    }

    #region Object Mother / Test Data Factory Presets

    /// <summary>
    /// Preset Object Mother factory: Creates a blocker task and a blocked task graph.
    /// </summary>
    public static (TaskItem Blocker, TaskItem Blocked) CreateBlockedChain(int blockerId = 1, int blockedId = 2)
    {
        var blocker = new TaskItemBuilder().WithId(blockerId).WithTitle("Blocker Task").Build();
        var blocked = new TaskItemBuilder().WithId(blockedId).WithTitle("Blocked Task").WithInverseRelation(blocker, RelationType.Blocks).Build();
        return (blocker, blocked);
    }

    /// <summary>
    /// Preset Object Mother factory: Creates a parent task with specified number of subtasks.
    /// </summary>
    public static (TaskItem Parent, List<SubtaskItem> Subtasks) CreateParentWithSubtasks(int subtaskCount, int parentId = 1)
    {
        var parentBuilder = new TaskItemBuilder().WithId(parentId).WithTitle("Parent Task");
        List<SubtaskItem> subtasks = [];
        for (var i = 1; i <= subtaskCount; i++)
        {
            var subtask = new SubtaskItemBuilder()
                .WithId(parentId * 100 + i)
                .WithTitle($"Subtask {i}")
                .WithSortOrder(i - 1)
                .Build();
            subtasks.Add(subtask);
            parentBuilder.WithSubtask(subtask);
        }
        return (parentBuilder.Build(), subtasks);
    }

    #endregion
}

/// <summary>
/// Builder для SubtaskItem в тестах
/// </summary>
public class SubtaskItemBuilder : EntityBuilder<SubtaskItem, SubtaskItemBuilder>
{
    private string _title = "Test Subtask";
    private string? _description;
    private TaskStatus _status = TaskStatus.Planned;
    private bool _isFavorite;
    private bool _hideUnderSpoiler;
    private int? _interest;
    private int? _complexity;
    private int? _estimatedMinutes;
    private int _sortOrder;
    private int _parentTaskId;

    public SubtaskItemBuilder WithTitle(string title) { _title = title; return this; }
    public SubtaskItemBuilder WithDescription(string? desc) { _description = desc; return this; }
    public SubtaskItemBuilder WithStatus(TaskStatus status) { _status = status; return this; }
    public SubtaskItemBuilder WithFavorite(bool fav = true) { _isFavorite = fav; return this; }
    public SubtaskItemBuilder WithHideUnderSpoiler(bool hide = true) { _hideUnderSpoiler = hide; return this; }
    public SubtaskItemBuilder WithInterest(int? interest) { _interest = interest; return this; }
    public SubtaskItemBuilder WithComplexity(int? complexity) { _complexity = complexity; return this; }
    public SubtaskItemBuilder WithEstimatedMinutes(int? minutes) { _estimatedMinutes = minutes; return this; }
    public SubtaskItemBuilder WithSortOrder(int order) { _sortOrder = order; return this; }
    public SubtaskItemBuilder WithParentTaskId(int parentId) { _parentTaskId = parentId; return this; }

    public override SubtaskItem Build()
    {
        return new SubtaskItem
        {
            Id = Id,
            Title = _title,
            Description = _description,
            Status = _status,
            IsFavorite = _isFavorite,
            HideUnderSpoiler = _hideUnderSpoiler,
            Interest = _interest,
            Complexity = _complexity,
            EstimatedMinutes = _estimatedMinutes,
            SortOrder = _sortOrder,
            ParentTaskId = _parentTaskId,
            CreatedDate = DateTime.UtcNow,
            LastChangesOn = DateTime.UtcNow
        };
    }
}
