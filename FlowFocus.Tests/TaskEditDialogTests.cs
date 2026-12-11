using Bunit;
using FlowFocus.Blazor.Components;
using FlowFocus.Blazor.EditDialogContents;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data.Repositories;
using FlowFocus.Presentation;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Models;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Services;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

public class TaskEditDialogTests : IntegrationTestBase
{
    private readonly ISettingsRepository _settingsRepo;
    private readonly ITagSessionService _tagSessionService;

    public TaskEditDialogTests()
    {
        _settingsRepo = Substitute.For<ISettingsRepository>();
        _settingsRepo.GetUserSettings().Returns(new UserSettings());

        _tagSessionService = Substitute.For<ITagSessionService>();
        _tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([]);
        _tagSessionService.GetSuggestedConditions(Arg.Any<int>()).Returns([]);
    }

    private TaskEditorState CreateEditorState()
    {
        return new TaskEditorState(
            TaskRepo,
            _settingsRepo,
            PriorityRepo,
            TagRepo,
            ConditionRepo,
            _tagSessionService,
            PlannerService,
            NotificationService);
    }

    /// <summary>
    /// Test 1: Normal saving of a task via TaskEditorState.
    /// </summary>
    [Fact]
    public void SaveTask_NormalNewTask_SavesTaskSuccessfully()
    {
        // Arrange
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Обычная задача");

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        result.ErrorMessage.Should().BeNull();
        var saved = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Обычная задача");
        saved.Should().NotBeNull();
        saved!.Status.Should().Be(TaskStatus.Planned);
    }

    /// <summary>
    /// Test 2: Saving task A after adding a relation to task B.
    /// </summary>
    [Fact]
    public void SaveTask_TaskAWithRelationToTaskB_SavesRelationSuccessfully()
    {
        // Arrange
        var taskB = new TaskItemBuilder().WithId(2).WithTitle("Задача Б").Build();
        TaskRepo.Add(taskB);

        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Задача А");
        editor.Relations.Add(new RelationDto
        {
            Type = RelationType.RelatedTo,
            TargetTask = taskB
        });

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var savedA = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Задача А");
        savedA.Should().NotBeNull();

        var relationsA = Context.TaskRelations.Where(r => r.SourceTaskId == savedA!.Id || r.TargetTaskId == savedA.Id).ToList();
        relationsA.Should().NotBeEmpty();
    }

    /// <summary>
    /// Test 3: Updating an existing task via TaskEditorState.
    /// </summary>
    [Fact]
    public void SaveTask_EditExistingTask_UpdatesTaskSuccessfully()
    {
        // Arrange
        var existing = new TaskItemBuilder().WithId(10).WithTitle("Старое название").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(existing);

        var dialogTask = TaskRepo.GetById(10)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTask);
        editor.Task.Title = "Новое название";

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var updated = TaskRepo.GetById(10);
        updated.Should().NotBeNull();
        updated!.Title.Should().Be("Новое название");
    }

    /// <summary>
    /// Test 4: Updating an existing task A with added relation to task B via TaskEditorState.
    /// </summary>
    [Fact]
    public void SaveTask_EditExistingTaskAWithNewRelationToTaskB_UpdatesSuccessfully()
    {
        // Arrange
        var taskA = new TaskItemBuilder().WithId(10).WithTitle("Задача А").WithStatus(TaskStatus.Planned).Build();
        var taskB = new TaskItemBuilder().WithId(20).WithTitle("Задача Б").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        var dialogTaskA = TaskRepo.GetById(10)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTaskA);
        editor.Relations.Add(new RelationDto
        {
            Type = RelationType.RelatedTo,
            TargetTask = taskB
        });

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var updatedA = TaskRepo.GetById(10);
        updatedA.Should().NotBeNull();

        var relationsA = Context.TaskRelations.Where(r => r.SourceTaskId == 10 || r.TargetTaskId == 10).ToList();
        relationsA.Should().NotBeEmpty();
    }

    /// <summary>
    /// Test 5: Link task B to task A in database, open task A in TaskEditorState, and save task A with no changes.
    /// </summary>
    [Fact]
    public void SaveTask_TaskBLinkedToTaskA_SaveTaskAWithNoChanges_SavesSuccessfully()
    {
        // Arrange
        var taskA = new TaskItemBuilder().WithId(10).WithTitle("Задача А").WithStatus(TaskStatus.Planned).Build();
        var taskB = new TaskItemBuilder().WithId(20).WithTitle("Задача Б").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        // Link Task B to Task A (Source = Task B, Target = Task A)
        TaskRelation relation = new()
        {
            SourceTaskId = taskB.Id,
            TargetTaskId = taskA.Id,
            Type = RelationType.RelatedTo,
            LastChangesOn = DateTime.UtcNow
        };
        Context.TaskRelations.Add(relation);
        Context.SaveChanges();

        // Detach all entities to simulate detached AsNoTracking entities in real app
        Context.ChangeTracker.Clear();

        // Get Task A from repository with navigation properties populated
        var dialogTaskA = TaskRepo.GetById(10)!;
        dialogTaskA.InverseRelations.Should().NotBeEmpty();

        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTaskA);

        // Act: Save Task A with no changes
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();

        var savedA = TaskRepo.GetById(10);
        savedA.Should().NotBeNull();

        var relationsA = Context.TaskRelations.Where(r => r.SourceTaskId == 10 || r.TargetTaskId == 10).ToList();
        relationsA.Should().NotBeEmpty();
    }

    /// <summary>
    /// Test 6: Creating a new task with subtasks via TaskEditorState.
    /// Subtasks should be bound to parent, have planned status, copy properties, and live-bind ScheduledDate to parent.
    /// </summary>
    [Fact]
    public void SaveTask_NewTaskWithSubtasks_CreatesParentAndLiveBoundSubtasks()
    {
        // Arrange
        DateTime initialDate = new(2026, 9, 20);
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Родительская задача с подзадачами");

        editor.Task.ScheduledDate = initialDate;
        editor.Task.DateSource = DateSource.AutoFixed;

        editor.Subtasks.Add(new SubtaskDto
        {
            Title = "Подзадача 1",
            EstimatedMinutes = 25,
            Complexity = 4,
            Interest = 7,
            IsFavorite = true
        });
        editor.Subtasks.Add(new SubtaskDto
        {
            Title = "Подзадача 2",
            EstimatedMinutes = 40,
            Complexity = 8,
            Interest = 3,
            HideUnderSpoiler = true
        });

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var savedParent = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Родительская задача с подзадачами");
        savedParent.Should().NotBeNull();
        savedParent!.ScheduledDate.Should().Be(initialDate);
        savedParent.Subtasks.Should().HaveCount(2);

        var sub1 = savedParent.Subtasks.FirstOrDefault(s => s.Title == "Подзадача 1");
        sub1.Should().NotBeNull();
        sub1!.ParentTaskId.Should().Be(savedParent.Id);
        sub1.Status.Should().Be(TaskStatus.Planned);
        sub1.EstimatedMinutes.Should().Be(25);
        sub1.Complexity.Should().Be(4);
        sub1.Interest.Should().Be(7);
        sub1.IsFavorite.Should().BeTrue();

        var sub2 = savedParent.Subtasks.FirstOrDefault(s => s.Title == "Подзадача 2");
        sub2.Should().NotBeNull();
        sub2!.ParentTaskId.Should().Be(savedParent.Id);
        sub2.Status.Should().Be(TaskStatus.Planned);
        sub2.EstimatedMinutes.Should().Be(40);
        sub2.Complexity.Should().Be(8);
        sub2.Interest.Should().Be(3);
        sub2.HideUnderSpoiler.Should().BeTrue();
    }

    /// <summary>
    /// Test 7: Updating an existing task by adding a new subtask via TaskEditorState.
    /// </summary>
    [Fact]
    public void SaveTask_EditExistingTask_AddNewSubtask_SavesSubtaskAndLiveBindsDate()
    {
        // Arrange
        DateTime initialDate = new(2026, 9, 10);
        var existing = new TaskItemBuilder()
            .WithId(100)
            .WithTitle("Существующая задача")
            .WithScheduledDate(initialDate, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(existing);

        var dialogTask = TaskRepo.GetById(100)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTask);

        editor.Subtasks.Add(new SubtaskDto
        {
            Title = "Новая добавленная подзадача",
            EstimatedMinutes = 15,
            Complexity = 2
        });

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var updatedParent = TaskRepo.GetById(100);
        updatedParent.Should().NotBeNull();
        updatedParent!.Subtasks.Should().HaveCount(1);

        var addedSubtask = updatedParent.Subtasks.First();
        addedSubtask.Title.Should().Be("Новая добавленная подзадача");
        addedSubtask.ParentTaskId.Should().Be(100);
    }

    [Fact]
    public async Task TaskDateRow_WhenTaskIsRootTask_RendersScheduledDate()
    {
        // Arrange
        await using BunitContext ctx = new();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Render<MudPopoverProvider>();

        var task = new TaskItemBuilder()
            .WithId(400)
            .WithTitle("Обычная задача")
            .WithScheduledDate(new DateTime(2026, 9, 15), DateSource.Manual)
            .Build();

        // Act
        var cut = ctx.Render<TaskDateRow>(parameters => parameters
            .Add(p => p.Task, task)
            .Add(p => p.Today, TodoDay.Today)
        );

        // Assert
        cut.Markup.Should().Contain("15.09.2026");
        cut.FindComponent<MudIcon>().Instance.Icon.Should().Be(Icons.Material.Filled.Event);
        cut.FindComponent<MudTooltip>().Instance.Text.Should().Be("Дата задана вручную");
    }

    [Fact]
    public async Task TaskDateRow_RendersDistinctIconsAndTooltips_ForAllDateSourcesAndBugFallback()
    {
        await using BunitContext ctx = new();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Render<MudPopoverProvider>();

        var date = TodoDay.Today.Tomorrow.ToDateTime();

        // 1. AutoFlexible
        var autoFlexTask = new TaskItemBuilder()
            .WithId(401)
            .WithScheduledDate(date, DateSource.AutoFlexible)
            .Build();
        var cutFlex = ctx.Render<TaskDateRow>(p => p.Add(x => x.Task, autoFlexTask).Add(x => x.Today, TodoDay.Today));
        cutFlex.FindComponent<MudIcon>().Instance.Icon.Should().Be(Icons.Material.Filled.AutoMode);
        cutFlex.FindComponent<MudTooltip>().Instance.Text.Should().Contain("Авто-распределение");

        // 2. AutoFixed + IsRecurring
        var recurringTask = new TaskItemBuilder()
            .WithId(402)
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .Build();
        var cutRec = ctx.Render<TaskDateRow>(p => p.Add(x => x.Task, recurringTask).Add(x => x.Today, TodoDay.Today));
        cutRec.FindComponent<MudIcon>().Instance.Icon.Should().Be(Icons.Material.Filled.EventRepeat);
        cutRec.FindComponent<MudTooltip>().Instance.Text.Should().Contain("расписанию повторения");

        // 3. AutoFixed + Pulled Blocker
        var target = new TaskItemBuilder()
            .WithId(403)
            .WithTitle("Подписать договор")
            .WithScheduledDate(date, DateSource.Manual)
            .WithStatus(TaskStatus.Blocked)
            .Build();
        var pulledBlocker = new TaskItemBuilder()
            .WithId(404)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        pulledBlocker.Relations.Add(new TaskRelation
        {
            SourceTaskId = pulledBlocker.Id,
            TargetTaskId = target.Id,
            TargetTask = target,
            Type = RelationType.Blocks
        });
        var cutBlocker = ctx.Render<TaskDateRow>(p => p.Add(x => x.Task, pulledBlocker).Add(x => x.Today, TodoDay.Today));
        var blockerIcon = cutBlocker.FindComponent<MudIcon>().Instance;
        blockerIcon.Icon.Should().Be(Icons.Material.Filled.Link);
        blockerIcon.Color.Should().Be(Color.Warning);
        cutBlocker.FindComponent<MudTooltip>().Instance.Text.Should().Contain("Подписать договор");

        // 4. AutoFixed + !IsRecurring without active fixed-date blocked target -> BugReport fallback
        var anomalyTask = new TaskItemBuilder()
            .WithId(405)
            .WithScheduledDate(date, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var cutAnomaly = ctx.Render<TaskDateRow>(p => p.Add(x => x.Task, anomalyTask).Add(x => x.Today, TodoDay.Today));
        var anomalyIcon = cutAnomaly.FindComponent<MudIcon>().Instance;
        anomalyIcon.Icon.Should().Be(Icons.Material.Filled.BugReport);
        anomalyIcon.Color.Should().Be(Color.Error);
        cutAnomaly.FindComponent<MudTooltip>().Instance.Text.Should().Contain("Неожиданный источник даты");
    }

    [Fact]
    public void TaskEditorState_WhenExistingTaskIsAutoFixed_ScheduledDateMirrorIsNull()
    {
        // Arrange
        var task = new TaskItemBuilder()
            .WithId(501)
            .WithTitle("Повторяющаяся авто-задача")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(new DateTime(2026, 9, 20), DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        // Act
        var editor = CreateEditorState();
        editor.Initialize(existingTask: task);

        // Assert: Поле ввода даты должно быть пустым (отображая плейсхолдер "Автоматически")
        editor.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void TaskEditorState_SetScheduledDate_WhenClearedOnNormalTask_SetsAutoFlexibleAndNull()
    {
        // Arrange
        var task = new TaskItemBuilder()
            .WithId(502)
            .WithTitle("Обычная задача с датой")
            .WithScheduledDate(new DateTime(2026, 9, 25), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(existingTask: task);

        // Act: Пользователь сбрасывает дату
        editor.SetScheduledDate(null);

        // Assert
        editor.ScheduledDate.Should().BeNull();
        editor.Task.ScheduledDate.Should().BeNull();
        editor.Task.DateSource.Should().Be(DateSource.AutoFlexible);
    }

    [Fact]
    public void TaskEditorState_SetScheduledDate_WhenClearedOnRecurringTask_SetsAutoFixedAndNull()
    {
        // Arrange
        var task = new TaskItemBuilder()
            .WithId(503)
            .WithTitle("Повторяющаяся с ручной датой")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(new DateTime(2026, 9, 25), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(existingTask: task);

        // Act: Пользователь сбрасывает дату
        editor.SetScheduledDate(null);

        // Assert: статус должен сброситься в AutoFixed, дата null, не откатываясь к Today/Manual
        editor.ScheduledDate.Should().BeNull();
        editor.Task.ScheduledDate.Should().BeNull();
        editor.Task.DateSource.Should().Be(DateSource.AutoFixed);
    }

    [Fact]
    public void TaskEditorState_SetRecurring_WhenTurnedOnWithAutomaticDate_SetsAutoFixedAndNull()
    {
        // Arrange: новая задача
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Новая задача");

        // Act: включаем повторение
        editor.SetRecurring(true);

        // Assert
        editor.ScheduledDate.Should().BeNull();
        editor.Task.ScheduledDate.Should().BeNull();
        editor.Task.DateSource.Should().Be(DateSource.AutoFixed);
    }

    [Fact]
    public void SaveTask_NewRecurringTaskWithAutoDate_NormalizesToTodayAndAutoFixed()
    {
        // Arrange
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Новая повторяющаяся задача");
        editor.SetRecurring(true);

        // Act: сохраняем задачу
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var saved = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Новая повторяющаяся задача");
        saved.Should().NotBeNull();
        saved!.IsRecurring.Should().BeTrue();
        saved.DateSource.Should().Be(DateSource.AutoFixed);
        saved.ScheduledDate.Should().Be(TodoDay.Today.ToDateTime());
    }

    [Fact]
    public void SaveTask_WithPastDate_WhenConfirmed_CompletesTaskRetroactively()
    {
        // Arrange
        var pastDate = TodoDay.Today.ToDateTime().AddDays(-2);
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Задача в прошлом");
        editor.SetScheduledDate(pastDate);

        // Act
        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = editor.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        // Assert
        result.Success.Should().BeTrue();
        result.CompletedRetroactively.Should().BeTrue();

        var saved = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Задача в прошлом");
        saved.Should().NotBeNull();
        saved!.Status.Should().Be(TaskStatus.Completed);
        saved.CompletedDate.Should().Be(pastDate.Date);
    }

    [Fact]
    public void SaveTask_WithPastDate_WhenNotConfirmed_DoesNotSaveTask()
    {
        // Arrange
        var pastDate = TodoDay.Today.ToDateTime().AddDays(-2);
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Несохранённая задача");
        editor.SetScheduledDate(pastDate);

        // Act
        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = editor.Save(TaskSaveConfirmations.None);

        // Assert
        result.Success.Should().BeFalse();
        var saved = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Несохранённая задача");
        saved.Should().BeNull();
    }

    [Fact]
    public void SaveTask_WithTodayDate_DoesNotPromptConfirmation()
    {
        // Arrange
        var today = TodoDay.Today.ToDateTime();
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Сегодняшняя задача");
        editor.SetScheduledDate(today);

        // Act
        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().BeEmpty();

        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        var saved = TaskRepo.GetAll().FirstOrDefault(t => t.Title == "Сегодняшняя задача");
        saved.Should().NotBeNull();
        saved!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void SaveTask_EditExistingTask_WhenDateChangedToPast_PromptsAndCompletes()
    {
        // Arrange
        var existing = new TaskItemBuilder()
            .WithId(200)
            .WithTitle("Существующая задача")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(existing);

        var pastDate = TodoDay.Today.ToDateTime().AddDays(-3);
        var dialogTask = TaskRepo.GetById(200)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTask);
        editor.SetScheduledDate(pastDate);

        // Act
        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = editor.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        // Assert
        result.Success.Should().BeTrue();
        var saved = TaskRepo.GetById(200);
        saved.Should().NotBeNull();
        saved!.Status.Should().Be(TaskStatus.Completed);
        saved.CompletedDate.Should().Be(pastDate.Date);
    }

    [Fact]
    public void SaveTask_WithPastDate_WhenRecurringTaskConfirmed_CompletesAndSpawnsNextInstance()
    {
        // Arrange
        var pastDate = TodoDay.Today.Yesterday.ToDateTime();
        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Ежедневная задача в прошлом");
        editor.SetRecurring(true);
        editor.SetScheduledDate(pastDate);

        // Act
        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = editor.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        // Assert
        result.Success.Should().BeTrue();
        var allTasks = TaskRepo.GetAll().ToList();
        var completed = allTasks.FirstOrDefault(t => t.Title == "Ежедневная задача в прошлом" && t.Status == TaskStatus.Completed);
        completed.Should().NotBeNull();
        completed!.CompletedDate.Should().Be(pastDate.Date);

        var nextInstance = allTasks.FirstOrDefault(t => t.RecurrenceSourceId == completed.Id);
        nextInstance.Should().NotBeNull();
        nextInstance!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void TaskEditorState_SetRecurring_WhenTurnedOffWithManualDate_PreservesManualDate()
    {
        // Arrange
        var manualDate = TodoDay.Today.AddDays(3).ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(520)
            .WithTitle("Повторка с ручной датой")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(manualDate, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(existingTask: task);

        // Act
        editor.SetRecurring(false);

        // Assert
        editor.Task.IsRecurring.Should().BeFalse();
        editor.Task.DateSource.Should().Be(DateSource.Manual);
        editor.Task.ScheduledDate.Should().Be(manualDate);
        editor.ScheduledDate.Should().Be(manualDate);
    }

    [Fact]
    public void TaskEditorState_SetRecurring_WhenTurnedOffWithAutoFixed_ClearsDateAndSetsAutoFlexible()
    {
        // Arrange
        var autoDate = TodoDay.Today.AddDays(1).ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(521)
            .WithTitle("Повторка с авто датой")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(autoDate, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(existingTask: task);

        // Act
        editor.SetRecurring(false);

        // Assert
        editor.Task.IsRecurring.Should().BeFalse();
        editor.Task.DateSource.Should().Be(DateSource.AutoFlexible);
        editor.Task.ScheduledDate.Should().BeNull();
        editor.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void SaveTask_WhenRaisingBlockedTaskPriority_CascadesToActiveBlockerAndIgnoresCompletedBlocker()
    {
        // Arrange
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var low = priorities[^1];

        var activeBlocker = new TaskItemBuilder()
            .WithId(530)
            .WithTitle("Активный блокер")
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned)
            .Build();

        var completedBlocker = new TaskItemBuilder()
            .WithId(531)
            .WithTitle("Завершённый блокер")
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Completed)
            .Build();

        var blockedTask = new TaskItemBuilder()
            .WithId(532)
            .WithTitle("Заблокированная задача")
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Blocked)
            .Build();

        Context.Tasks.AddRange(activeBlocker, completedBlocker, blockedTask);
        Context.TaskRelations.AddRange(
            new TaskRelation { Id = 5301, SourceTaskId = activeBlocker.Id, TargetTaskId = blockedTask.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 5302, SourceTaskId = completedBlocker.Id, TargetTaskId = blockedTask.Id, Type = RelationType.Blocks }
        );
        Context.SaveChanges();

        var dialogTask = TaskRepo.GetById(blockedTask.Id)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: dialogTask);
        editor.Task.PriorityId = critical.Id;

        // Act
        var result = editor.Save();

        // Assert
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();
        TaskRepo.GetById(blockedTask.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(activeBlocker.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(completedBlocker.Id)!.PriorityId.Should().Be(low.Id);
    }

    [Fact]
    public void TaskEditorState_AddTagAndCondition_DefersSessionUsageUntilSaveEvenWhenAlreadyAddedToLocalCollection()
    {
        // Arrange
        var tag = TagRepo.GetOrCreate("Дом");
        var condition = ConditionRepo.GetOrCreate("Интернет");

        var editor = CreateEditorState();
        editor.Initialize(initialTitle: "Тест тегов и условий");

        // Имитация поведения LabelInputBase.AddLabel, который добавляет Id до вызова OnLabelAdded
        editor.SelectedTagIds.Add(tag.Id);
        editor.SelectedConditionIds.Add(condition.Id);

        // Act 1: при выборе в черновике сессия не должна мутироваться до Save
        editor.AddTag(tag);
        editor.AddCondition(condition);

        _tagSessionService.DidNotReceive().MarkTagUsed(Arg.Any<Tag>());
        _tagSessionService.DidNotReceive().MarkConditionUsed(Arg.Any<ExternalCondition>());

        // Act 2: при сохранении метки фиксируются в сессии
        editor.Save().Success.Should().BeTrue();

        // Assert
        _tagSessionService.Received(1).MarkTagUsed(Arg.Is<Tag>(t => t.Id == tag.Id));
        _tagSessionService.Received(1).MarkConditionUsed(Arg.Is<ExternalCondition>(c => c.Id == condition.Id));
    }

    [Fact]
    public async Task TaskList_WithFiltersAndTagsAndConditions_RendersSelectAllFiltersSuccessfully()
    {
        // Arrange
        var tag = TagRepo.GetOrCreate("Тег1");
        var cond = ConditionRepo.GetOrCreate("Условие1");
        var task = new TaskItemBuilder().WithId(540).WithTitle("Задача фильтра").WithStatus(TaskStatus.Planned).Build();
        task.Tags.Add(new() { TaskId = task.Id, TagId = tag.Id });
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = cond.Id });
        TaskRepo.Add(task);

        await using BunitContext listCtx = new();
        listCtx.Services.AddMudServices();
        listCtx.Services.AddPresentationLayer();
        listCtx.Services.AddSingleton<ITaskRepository>(TaskRepo);
        listCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        listCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        listCtx.Services.AddSingleton<ISettingsRepository>(_settingsRepo);
        listCtx.Services.AddSingleton<INotificationService>(NotificationService);
        listCtx.Services.AddSingleton<IDialogService>(Substitute.For<IDialogService>());
        listCtx.Services.AddSingleton<ISnackbar>(Substitute.For<ISnackbar>());
        listCtx.Services.AddSingleton<IPlannerService>(PlannerService);
        listCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        listCtx.Render<MudPopoverProvider>();

        // Act
        var cut = listCtx.Render<TaskList>(parameters => parameters
            .Add(p => p.ShowFilters, true)
            .Add(p => p.ShowTitle, false)
        );

        // Assert
        var selects = cut.FindComponents<MudSelect<int?>>();
        selects.Should().HaveCount(2);
        selects.Should().OnlyContain(s => s.Instance.SelectAll && s.Instance.Clearable);
        selects.Should().OnlyContain(s => s.Instance.SelectAllText == "Выделить все");
    }

    [Fact]
    public async Task TaskEditDialog_InvertedConditionCheckbox_DefaultsToTrue_AndSavesFalseWhenUnchecked()
    {
        // Arrange: условие "Живу один" (IsActive = false) уже привязано с RequireActive = true
        var condition = ConditionRepo.GetOrCreate("Живу один");
        var task = new TaskItemBuilder()
            .WithId(541)
            .WithTitle("Уборка")
            .WithStatus(TaskStatus.Blocked)
            .Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        var loadedTask = TaskRepo.GetById(541)!;
        var editor = CreateEditorState();
        editor.Initialize(existingTask: loadedTask);

        editor.ConditionRequirements.Should().ContainKey(condition.Id).WhoseValue.Should().BeTrue();

        // Проверяем UI самого ConditionInput: чекбокс "Когда вкл." отмечен по умолчанию и переключает на "НЕ:"
        await using BunitContext inputCtx = new();
        inputCtx.Services.AddMudServices();
        inputCtx.Services.AddPresentationLayer();
        inputCtx.Services.AddSingleton<ITagRepository>(TagRepo);
        inputCtx.Services.AddSingleton<IExternalConditionRepository>(ConditionRepo);
        inputCtx.JSInterop.Mode = JSRuntimeMode.Loose;

        var selectedConditions = new List<ExternalCondition> { condition };
        var selectedIds = new HashSet<int> { condition.Id };
        var inputRequirements = new Dictionary<int, bool>(editor.ConditionRequirements);

        var inputCut = inputCtx.Render<ConditionInput>(p => p
            .Add(x => x.SelectedLabels, selectedConditions)
            .Add(x => x.SelectedLabelIds, selectedIds)
            .Add(x => x.ConditionRequirements, inputRequirements));

        var checkbox = inputCut.FindComponent<MudCheckBox<bool>>();
        checkbox.Instance.Value.Should().BeTrue();
        inputCut.Markup.Should().Contain("Живу один");
        inputCut.Markup.Should().NotContain("НЕ: Живу один");

        // Act: снимаем галочку (инвертируем условие) в UI и прокидываем изменение в TaskEditorState
        await inputCut.InvokeAsync(() => checkbox.Instance.ValueChanged.InvokeAsync(false));
        inputCut.Markup.Should().Contain("НЕ: Живу один");

        editor.SetConditionRequirement(condition.Id, false);
        var result = editor.Save();

        // Assert: в БД сохранилось RequireActive = false и задача разблокировалась (т.к. условие выкл.)
        result.Success.Should().BeTrue();
        Context.ChangeTracker.Clear();
        var saved = TaskRepo.GetById(541)!;
        saved.Conditions.Should().ContainSingle(c => c.ConditionId == condition.Id && !c.RequireActive);
        saved.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public async Task TaskConditions_RendersInvertedPrefixAndSatisfiedColorsCorrectly()
    {
        // Arrange
        var activeCond = new ExternalCondition { Id = 1, Name = "Гости", IsActive = true };
        var inactiveCond = new ExternalCondition { Id = 2, Name = "Дождь", IsActive = false };

        var task = new TaskItemBuilder().WithId(542).WithTitle("Тест чипов").Build();
        task.Conditions.Add(new() { ConditionId = 1, Condition = activeCond, RequireActive = false });   // не выполнено -> красный
        task.Conditions.Add(new() { ConditionId = 2, Condition = inactiveCond, RequireActive = false }); // выполнено -> зелёный

        await using BunitContext ctx = new();
        ctx.Services.AddMudServices();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;

        // Act
        var cut = ctx.Render<TaskConditions>(p => p
            .Add(x => x.Task, task)
            .Add(x => x.DisplayMode, DisplayMode.List));

        // Assert
        var chips = cut.FindComponents<MudChip<string>>();
        chips.Should().HaveCount(2);

        chips[0].Markup.Should().Contain("НЕ: Гости");
        chips[0].Instance.Style.Should().Contain("#FFEBEE"); // заблокировано

        chips[1].Markup.Should().Contain("НЕ: Дождь");
        chips[1].Instance.Style.Should().Contain("#E8F5E9"); // выполнено
    }
}
