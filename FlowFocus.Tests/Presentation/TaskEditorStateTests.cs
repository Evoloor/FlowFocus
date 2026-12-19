using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Models;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using NSubstitute;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

[Collection("StaticState")]
public class TaskEditorStateTests : IntegrationTestBase
{
    private readonly ITagSessionService _tagSessionService;

    public TaskEditorStateTests()
    {
        _tagSessionService = Substitute.For<ITagSessionService>();
        _tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([]);
        _tagSessionService.GetSuggestedConditions(Arg.Any<int>()).Returns([]);
    }

    private TaskEditorState CreateState(IPlannerService? plannerService = null)
    {
        return new TaskEditorState(
            TaskRepo,
            SettingsRepo,
            PriorityRepo,
            TagRepo,
            ConditionRepo,
            _tagSessionService,
            plannerService ?? PlannerService,
            NotificationService);
    }

    [Fact]
    public void Initialize_NewTask_AppliesDefaultPriorityAndInitialTitle()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var defaultPriority = priorities[1];
        var settings = SettingsRepo.GetUserSettings();
        settings.DefaultPriorityId = defaultPriority.Id;
        SettingsRepo.UpdateSettings(settings);

        var sut = CreateState();
        sut.Initialize(initialTitle: "Новая задача");

        sut.IsEdit.Should().BeFalse();
        sut.Task.Title.Should().Be("Новая задача");
        sut.Task.PriorityId.Should().Be(defaultPriority.Id);
        sut.Task.Status.Should().Be(TaskStatus.Planned);
        sut.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void Initialize_ExistingTask_MapsScheduledDateByDateSource_AndLoadsRelationsAndTime()
    {
        var other = new TaskItemBuilder().WithId(101).WithTitle("Связанная").Build();
        TaskRepo.Add(other);

        var task = new TaskItemBuilder()
            .WithId(102)
            .WithTitle("Редактируемая")
            .WithScheduledDate(new DateTime(2026, 9, 20), DateSource.AutoFixed)
            .WithEstimatedMinutes(120)
            .Build();
        TaskRepo.Add(task);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = other.Id,
            TargetTaskId = task.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(102)!);

        sut.IsEdit.Should().BeTrue();
        sut.ScheduledDate.Should().BeNull();
        sut.EstimatedValue.Should().Be(2);
        sut.TimeFormat.Should().Be(TimeFormat.Hours);
        sut.Relations.Should().ContainSingle(r => r.Type == RelationType.BlockedBy && r.TargetTask!.Id == other.Id);
    }

    [Fact]
    public void ShouldShowEscalationTable_ReflectsHighestPriorityAndExistingEscalations()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var highest = priorities[0];
        var low = priorities[^1];

        var sut = CreateState();
        sut.Initialize();

        sut.Task.PriorityId = highest.Id;
        sut.ShouldShowEscalationTable.Should().BeFalse();

        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = highest.Id,
            EscalationDate = TodoDay.Today.AddDays(2).ToDateTime()
        });
        sut.ShouldShowEscalationTable.Should().BeTrue();

        sut.Escalations.Clear();
        sut.Task.PriorityId = low.Id;
        sut.ShouldShowEscalationTable.Should().BeTrue();
    }

    [Fact]
    public void SetRecurring_FalseToTrue_ClearsRelationsAndDeletesPersistedOnesOnSave()
    {
        var other = new TaskItemBuilder().WithId(110).WithTitle("Другая").Build();
        var task = new TaskItemBuilder().WithId(111).WithTitle("Обычная").Build();
        TaskRepo.Add(other);
        TaskRepo.Add(task);

        var rel = new TaskRelation
        {
            SourceTaskId = task.Id,
            TargetTaskId = other.Id,
            Type = RelationType.RelatedTo
        };
        Context.TaskRelations.Add(rel);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(task.Id)!);
        sut.Relations.Should().ContainSingle();

        // Имитация поведения RecurrenceEditor: Task.IsRecurring ставится до вызова SetRecurring(true)
        sut.Task.IsRecurring = true;
        sut.SetRecurring(true);

        sut.Relations.Should().BeEmpty();
        sut.Task.DateSource.Should().Be(DateSource.AutoFixed);
        sut.ScheduledDate.Should().BeNull();

        var saveResult = sut.Save();
        saveResult.Success.Should().BeTrue();
        Context.TaskRelations.Where(r => r.SourceTaskId == task.Id || r.TargetTaskId == task.Id).Should().BeEmpty();
    }

    [Fact]
    public void SetRecurring_TrueToTrue_DoesNotClearNewlyAddedRelations_AndFalseResetsScopesAndEscalations()
    {
        var other = new TaskItemBuilder().WithId(115).WithTitle("Цель").Build();
        var recurring = new TaskItemBuilder()
            .WithId(116)
            .WithTitle("Повторная")
            .WithDayOfYearRecurrence(5, 10)
            .WithScheduledDate(new DateTime(2026, 5, 10), DateSource.Manual)
            .Build();
        TaskRepo.Add(other);
        TaskRepo.Add(recurring);

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(recurring.Id)!);

        sut.Relations.Add(new RelationDto
        {
            Type = RelationType.RelatedTo,
            TargetTask = other,
            Scope = RelationScope.SourceSeries,
            RecurringRuleId = 99
        });
        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = PriorityRepo.GetAllOrdered()[0].Id,
            EscalationDate = TodoDay.Today.AddDays(5).ToDateTime(),
            IsRecurring = true
        });

        sut.SetRecurring(true);
        sut.Relations.Should().ContainSingle();

        sut.SetRecurring(false);

        sut.Task.IsRecurring.Should().BeFalse();
        sut.Task.DateSource.Should().Be(DateSource.Manual);
        sut.ScheduledDate.Should().Be(new DateTime(2026, 5, 10));
        sut.Relations.Single().Scope.Should().Be(RelationScope.InstanceOnly);
        sut.Relations.Single().RecurringRuleId.Should().BeNull();
        sut.Escalations.Single().IsRecurring.Should().BeFalse();
    }

    [Fact]
    public void AnalyzeBeforeSave_AndSave_RecurringWithUnappliedEscalations_PreservesUnappliedWithoutConfirmation()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[^1];

        var sut = CreateState();
        sut.Initialize(initialTitle: "Повторная с эскалациями");
        sut.Task.PriorityId = low.Id;
        sut.SetRecurring(true);
        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });
        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(-1).ToDateTime(),
            IsApplied = true
        });

        var analysis = sut.AnalyzeBeforeSave();

        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().BeEmpty();
        sut.Escalations.Should().HaveCount(2);

        var saveResult = sut.Save();
        saveResult.Success.Should().BeTrue();
        saveResult.SavedTask!.PriorityEscalations.Should().HaveCount(2);
        saveResult.SavedTask!.PriorityEscalations.Should().ContainSingle(e => !e.IsApplied && e.TargetPriorityId == high.Id);
    }

    [Fact]
    public void AnalyzeBeforeSave_WithBlankTitle_ReturnsValidationError_AndSaveDoesNotPersist()
    {
        var sut = CreateState();
        sut.Initialize(initialTitle: "   ");

        var analysis = sut.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeFalse();
        analysis.ValidationErrors.Should().Contain("Название обязательно");

        var saveResult = sut.Save();
        saveResult.Success.Should().BeFalse();
        saveResult.ValidationErrors.Should().Contain("Название обязательно");
    }

    [Fact]
    public void Save_Subtasks_CreateUpdatePreserveStatusAndSoftDelete()
    {
        var (parent, subtasks) = TaskItemBuilder.CreateParentWithSubtasks(2, parentId: 130);
        subtasks[0].Status = TaskStatus.Completed;
        subtasks[0].CompletedDate = new DateTime(2026, 6, 1);
        TaskRepo.Add(parent);
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(parent.Id)!);

        sut.Subtasks[0].Title = "Обновлённая первая";
        sut.Subtasks[1].IsDeleted = true;
        sut.Subtasks.Add(new SubtaskDto { Title = "Новая третья", Complexity = 5 });

        var result = sut.Save();

        result.Success.Should().BeTrue();
        var reloaded = TaskRepo.GetById(parent.Id)!;
        reloaded.Subtasks.Should().HaveCount(2);
        reloaded.Subtasks.Should().ContainSingle(s =>
            s.Title == "Обновлённая первая" &&
            s.Status == TaskStatus.Completed &&
            s.CompletedDate == new DateTime(2026, 6, 1));
        reloaded.Subtasks.Should().ContainSingle(s => s.Title == "Новая третья" && s.Complexity == 5);
    }

    [Fact]
    public void RemoveRelation_DefersPersistedDeletionUntilSave_AndUpdatesBlockedStatuses()
    {
        var blocker = new TaskItemBuilder().WithId(140).WithTitle("Блокер").WithStatus(TaskStatus.Planned).Build();
        var target2 = new TaskItemBuilder().WithId(141).WithTitle("Цель 2").Build();
        var task = new TaskItemBuilder().WithId(142).WithTitle("Основная").WithStatus(TaskStatus.Blocked).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(target2);
        TaskRepo.Add(task);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = task.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(task.Id)!);

        var persisted = sut.Relations.Single();
        RelationDto unsaved = new() { Type = RelationType.RelatedTo, TargetTask = target2 };
        sut.Relations.Add(unsaved);

        sut.RemoveRelation(unsaved);
        sut.Relations.Should().ContainSingle(r => r.Id == persisted.Id);

        sut.RemoveRelation(persisted);
        sut.Relations.Should().BeEmpty();
        Context.TaskRelations.Where(r => r.Id == persisted.Id).Should().ContainSingle();

        var saveResult = sut.Save();
        saveResult.Success.Should().BeTrue();
        Context.TaskRelations.Where(r => r.Id == persisted.Id).Should().BeEmpty();
        TaskRepo.GetById(task.Id)!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void Save_PlannerBranching_CallsRecalculateOrActualizeAndUpdateBlockedAsExpected()
    {
        var plannerMock = Substitute.For<IPlannerService>();
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = true;
        SettingsRepo.UpdateSettings(settings);

        // 1. AutoDistributeEnabled = true и новая задача -> RecalculateAll
        var sutAuto = CreateState(plannerMock);
        sutAuto.Initialize(initialTitle: "Автораспределяемая");
        sutAuto.Save().Success.Should().BeTrue();

        plannerMock.Received(1).RecalculateAll(Arg.Any<UserSettings>());
        plannerMock.DidNotReceive().ActualizePriorities();
        plannerMock.DidNotReceive().UpdateBlockedStatuses();

        // 2. AutoDistributeEnabled = false + смена приоритета -> ActualizePriorities (без UpdateBlockedStatuses)
        plannerMock.ClearReceivedCalls();
        settings.AutoDistributeEnabled = false;
        SettingsRepo.UpdateSettings(settings);

        var existing = TaskRepo.GetAll().Single(t => t.Title == "Автораспределяемая");
        var priorities = PriorityRepo.GetAllOrdered();
        var sutManual = CreateState(plannerMock);
        sutManual.Initialize(existing);
        sutManual.Task.PriorityId = priorities[0].Id;
        sutManual.Save().Success.Should().BeTrue();

        plannerMock.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
        plannerMock.Received(1).ActualizePriorities();
        plannerMock.DidNotReceive().UpdateBlockedStatuses();

        // 3. AutoDistributeEnabled = false + изменение только описания -> ничего из ветки пересчёта не вызывается
        plannerMock.ClearReceivedCalls();
        var sutTitleOnly = CreateState(plannerMock);
        sutTitleOnly.Initialize(TaskRepo.GetById(existing.Id)!);
        sutTitleOnly.Task.Description = "Только описание";
        sutTitleOnly.Save().Success.Should().BeTrue();

        plannerMock.DidNotReceive().RecalculateAll(Arg.Any<UserSettings>());
        plannerMock.DidNotReceive().ActualizePriorities();
        plannerMock.DidNotReceive().UpdateBlockedStatuses();
    }

    [Fact]
    public void Suggestions_MergeSessionAndPopularUpToFiveWithoutDuplicatesOrSelected()
    {
        var t1 = TagRepo.GetOrCreate("T1");
        var t2 = TagRepo.GetOrCreate("T2");
        var t3 = TagRepo.GetOrCreate("T3");
        var t4 = TagRepo.GetOrCreate("T4");
        var t5 = TagRepo.GetOrCreate("T5");
        var t6 = TagRepo.GetOrCreate("T6");
        var t7 = TagRepo.GetOrCreate("T7");

        // Делаем теги популярными через сохранение задачи
        var popularTask = new TaskItemBuilder().WithId(160).WithTitle("Популярные").Build();
        popularTask.Tags = [.. new[] { t1, t2, t3, t4, t5, t6, t7 }.Select(t => new TaskTag { TagId = t.Id })];
        TaskRepo.Add(popularTask);

        _tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([t1, t2, t3]);

        var sut = CreateState();
        sut.Initialize();
        sut.AddTag(t1);

        sut.SuggestedTags.Should().HaveCount(5);
        sut.SuggestedTags.Should().NotContain(t => t.Id == t1.Id);
        sut.SuggestedTags.Select(t => t.Id).Should().OnlyHaveUniqueItems();

        sut.RemoveTag(t1);
        sut.SuggestedTags.Should().Contain(t => t.Id == t1.Id);
    }

    [Fact]
    public void DraftTagsAndConditions_PersistAndMarkUsedOnlyOnSave_NotOnCancelOrRemoval()
    {
        var sut = CreateState();
        sut.Initialize(initialTitle: "Атомарные метки");

        Tag draftTag = new() { Id = -1, Name = "НовыйТег" };
        ExternalCondition draftCond = new() { Id = -1, Name = "НовоеУсловие", IsActive = false };

        sut.AddTag(draftTag);
        sut.AddCondition(draftCond);
        sut.SetConditionRequirement(-1, false);

        // До Save ничего не пишется в БД и не отмечается в сессии
        TagRepo.GetByName("НовыйТег").Should().BeNull();
        ConditionRepo.GetByName("НовоеУсловие").Should().BeNull();
        _tagSessionService.DidNotReceive().MarkTagUsed(Arg.Any<Tag>());
        _tagSessionService.DidNotReceive().MarkConditionUsed(Arg.Any<ExternalCondition>());

        // Сохраняем: черновики материализуются, ConditionRequirements перепривязываются на реальный ID
        var result = sut.Save();
        result.Success.Should().BeTrue();

        var persistedTag = TagRepo.GetByName("НовыйТег");
        var persistedCond = ConditionRepo.GetByName("НовоеУсловие");
        persistedTag.Should().NotBeNull();
        persistedCond.Should().NotBeNull();

        var saved = TaskRepo.GetById(result.SavedTask!.Id)!;
        saved.Tags.Should().ContainSingle(tt => tt.TagId == persistedTag!.Id);
        saved.Conditions.Should().ContainSingle(tc => tc.ConditionId == persistedCond!.Id && !tc.RequireActive);

        _tagSessionService.Received(1).MarkTagUsed(Arg.Is<Tag>(t => t.Id == persistedTag!.Id));
        _tagSessionService.Received(1).MarkConditionUsed(Arg.Is<ExternalCondition>(c => c.Id == persistedCond!.Id));
    }

    [Fact]
    public void Save_WhenValidationFails_PreservesEscalationsDraft()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var low = priorities[^1];
        var high = priorities[0];

        var sut = CreateState();
        sut.Initialize(initialTitle: "Задача с эскалациями");
        sut.Task.PriorityId = low.Id;
        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(5).ToDateTime()
        });

        // Очищаем название, чтобы валидация упала
        sut.Task.Title = string.Empty;
        sut.SetRecurring(true);

        var result = sut.Save();

        result.Success.Should().BeFalse();
        result.ValidationErrors.Should().NotBeNullOrEmpty();
        sut.Escalations.Should().ContainSingle("неудачная валидация не должна очищать черновик эскалаций");
    }

    [Fact]
    public void SetRecurring_ToggledOnThenOff_RestoresRelationsWithoutDeletingOnSave()
    {
        var defaultPriority = PriorityRepo.GetAllOrdered()[1];
        var blocker = new TaskItemBuilder().WithId(170).WithTitle("Блокер").WithPriorityId(defaultPriority.Id).Build();
        var task = new TaskItemBuilder().WithId(171).WithTitle("Обычная").WithPriorityId(defaultPriority.Id).Build();
        TaskRepo.Add(blocker);
        TaskRepo.Add(task);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = task.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(task.Id)!);
        sut.Relations.Should().ContainSingle();

        sut.SetRecurring(true);
        sut.Relations.Should().BeEmpty();

        sut.SetRecurring(false);
        sut.Relations.Should().ContainSingle();

        var result = sut.Save();
        result.Success.Should().BeTrue();
        TaskRepo.GetById(task.Id)!.InverseRelations.Should().ContainSingle();
    }

    [Fact]
    public void RelationModule_SyncRelationsToTask_AppliesEditsToExistingBlockedByRelation()
    {
        var blocker1 = new TaskItemBuilder().WithId(180).WithTitle("Блокер 1").Build();
        var blocker2 = new TaskItemBuilder().WithId(181).WithTitle("Блокер 2").Build();
        var task = new TaskItemBuilder().WithId(182).WithTitle("Целевая").Build();
        TaskRepo.Add(blocker1);
        TaskRepo.Add(blocker2);
        TaskRepo.Add(task);

        var existingRel = new TaskRelation
        {
            SourceTaskId = blocker1.Id,
            TargetTaskId = task.Id,
            Type = RelationType.Blocks
        };
        Context.TaskRelations.Add(existingRel);
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var loaded = TaskRepo.GetById(task.Id)!;
        var plannerMock = Substitute.For<IPlannerService>();
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = false;
        SettingsRepo.UpdateSettings(settings);

        var sut = CreateState(plannerMock);
        sut.Initialize(loaded);
        sut.Relations.Should().ContainSingle();

        // Меняем целевую задачу у существующей BlockedBy-связи и её тип на Blocks
        sut.Relations[0].TargetTask = blocker2;
        sut.Relations[0].Type = RelationType.Blocks;

        var result = sut.Save();

        result.Success.Should().BeTrue();
        plannerMock.Received(1).ActualizePriorities();
        plannerMock.Received(1).UpdateBlockedStatuses();

        Context.ChangeTracker.Clear();
        var reloaded = TaskRepo.GetById(task.Id)!;
        reloaded.InverseRelations.Should().BeEmpty();
        reloaded.Relations.Should().ContainSingle(r =>
            r.SourceTaskId == task.Id &&
            r.TargetTaskId == blocker2.Id &&
            r.Type == RelationType.Blocks);
    }

    [Fact]
    public void Save_TaskBLinkedToTaskA_SaveTaskAWithNoChanges_PreservesIncomingRelation()
    {
        var taskA = new TaskItemBuilder().WithId(190).WithTitle("Задача А").WithStatus(TaskStatus.Planned).Build();
        var taskB = new TaskItemBuilder().WithId(191).WithTitle("Задача Б").WithStatus(TaskStatus.Planned).Build();
        TaskRepo.Add(taskA);
        TaskRepo.Add(taskB);

        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = taskB.Id,
            TargetTaskId = taskA.Id,
            Type = RelationType.RelatedTo,
            LastChangesOn = DateTime.UtcNow
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var dialogTaskA = TaskRepo.GetById(taskA.Id)!;
        dialogTaskA.InverseRelations.Should().NotBeEmpty();

        var sut = CreateState();
        sut.Initialize(existingTask: dialogTaskA);

        var result = sut.Save();

        result.Success.Should().BeTrue();
        var relationsA = Context.TaskRelations.Where(r => r.SourceTaskId == taskA.Id || r.TargetTaskId == taskA.Id).ToList();
        relationsA.Should().ContainSingle();
    }

    [Fact]
    public void Save_WithPastDate_RequiresConfirmationAndCompletesRetroactivelyWhenConfirmed()
    {
        var pastDate = TodoDay.Today.ToDateTime().AddDays(-2);

        var unconfirmedSut = CreateState();
        unconfirmedSut.Initialize(initialTitle: "Несохранённая задача");
        unconfirmedSut.SetScheduledDate(pastDate);

        unconfirmedSut.AnalyzeBeforeSave().Confirmations
            .Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);
        unconfirmedSut.Save(TaskSaveConfirmations.None).Success.Should().BeFalse();
        TaskRepo.GetAll().Should().NotContain(t => t.Title == "Несохранённая задача");

        var confirmedSut = CreateState();
        confirmedSut.Initialize(initialTitle: "Задача в прошлом");
        confirmedSut.SetScheduledDate(pastDate);
        var result = confirmedSut.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        result.Success.Should().BeTrue();
        result.CompletedRetroactively.Should().BeTrue();
        var saved = TaskRepo.GetAll().First(t => t.Title == "Задача в прошлом");
        saved.Status.Should().Be(TaskStatus.Completed);
        saved.CompletedDate.Should().Be(pastDate.Date);
    }

    [Fact]
    public void Save_WithTodayDate_DoesNotPromptRetroactiveConfirmation()
    {
        var sut = CreateState();
        sut.Initialize(initialTitle: "Сегодняшняя задача");
        sut.SetScheduledDate(TodoDay.Today.ToDateTime());

        sut.AnalyzeBeforeSave().Confirmations.Should().BeEmpty();
        var result = sut.Save();

        result.Success.Should().BeTrue();
        TaskRepo.GetAll().First(t => t.Title == "Сегодняшняя задача").Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void Save_EditExistingTask_WhenDateChangedToPast_PromptsAndCompletes()
    {
        var existing = new TaskItemBuilder()
            .WithId(200)
            .WithTitle("Существующая задача")
            .WithScheduledDate(TodoDay.Today.ToDateTime(), DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(existing);

        var pastDate = TodoDay.Today.ToDateTime().AddDays(-3);
        var sut = CreateState();
        sut.Initialize(existingTask: TaskRepo.GetById(200)!);
        sut.SetScheduledDate(pastDate);

        sut.AnalyzeBeforeSave().Confirmations
            .Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = sut.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        result.Success.Should().BeTrue();
        var saved = TaskRepo.GetById(200)!;
        saved.Status.Should().Be(TaskStatus.Completed);
        saved.CompletedDate.Should().Be(pastDate.Date);
    }

    [Fact]
    public void Save_WithPastDate_WhenRecurringTaskConfirmed_CompletesAndSpawnsNextInstance()
    {
        var pastDate = TodoDay.Today.Yesterday.ToDateTime();
        var sut = CreateState();
        sut.Initialize(initialTitle: "Ежедневная задача в прошлом");
        sut.SetRecurring(true);
        sut.SetScheduledDate(pastDate);

        sut.AnalyzeBeforeSave().Confirmations
            .Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.CompleteRetroactively);

        var result = sut.Save(new TaskSaveConfirmations(CompleteRetroactively: true));

        result.Success.Should().BeTrue();
        var allTasks = TaskRepo.GetAll();
        var completed = allTasks.FirstOrDefault(t => t.Title == "Ежедневная задача в прошлом" && t.Status == TaskStatus.Completed);
        completed.Should().NotBeNull();
        completed!.CompletedDate.Should().Be(pastDate.Date);

        var nextInstance = allTasks.FirstOrDefault(t => t.RecurrenceSourceId == completed.Id);
        nextInstance.Should().NotBeNull();
        nextInstance!.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void SetRecurring_WhenTurnedOffWithManualDate_PreservesManualDate()
    {
        var manualDate = TodoDay.Today.AddDays(3).ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(520)
            .WithTitle("Повторка с ручной датой")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(manualDate, DateSource.Manual)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var sut = CreateState();
        sut.Initialize(existingTask: task);
        sut.SetRecurring(false);

        sut.Task.IsRecurring.Should().BeFalse();
        sut.Task.DateSource.Should().Be(DateSource.Manual);
        sut.Task.ScheduledDate.Should().Be(manualDate);
        sut.ScheduledDate.Should().Be(manualDate);
    }

    [Fact]
    public void SetRecurring_WhenTurnedOffWithAutoFixed_ClearsDateAndSetsAutoFlexible()
    {
        var autoDate = TodoDay.Today.AddDays(1).ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(521)
            .WithTitle("Повторка с авто датой")
            .WithRecurrence(RecurrenceType.EveryN, interval: 1, unit: RecurrenceUnit.Days)
            .WithScheduledDate(autoDate, DateSource.AutoFixed)
            .WithStatus(TaskStatus.Planned)
            .Build();
        TaskRepo.Add(task);

        var sut = CreateState();
        sut.Initialize(existingTask: task);
        sut.SetRecurring(false);

        sut.Task.IsRecurring.Should().BeFalse();
        sut.Task.DateSource.Should().Be(DateSource.AutoFlexible);
        sut.Task.ScheduledDate.Should().BeNull();
        sut.ScheduledDate.Should().BeNull();
    }

    [Fact]
    public void Save_WhenRaisingBlockedTaskPriority_CascadesToActiveBlockerAndIgnoresCompletedBlocker()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var low = priorities[^1];

        var activeBlocker = new TaskItemBuilder().WithId(530).WithTitle("Активный блокер").WithPriorityId(low.Id).WithStatus(TaskStatus.Planned).Build();
        var completedBlocker = new TaskItemBuilder().WithId(531).WithTitle("Завершённый блокер").WithPriorityId(low.Id).WithStatus(TaskStatus.Completed).Build();
        var blockedTask = new TaskItemBuilder().WithId(532).WithTitle("Заблокированная задача").WithPriorityId(low.Id).WithStatus(TaskStatus.Blocked).Build();

        Context.Tasks.AddRange(activeBlocker, completedBlocker, blockedTask);
        Context.TaskRelations.AddRange(
            new TaskRelation { Id = 5301, SourceTaskId = activeBlocker.Id, TargetTaskId = blockedTask.Id, Type = RelationType.Blocks },
            new TaskRelation { Id = 5302, SourceTaskId = completedBlocker.Id, TargetTaskId = blockedTask.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        var sut = CreateState();
        sut.Initialize(existingTask: TaskRepo.GetById(blockedTask.Id)!);
        sut.Task.PriorityId = critical.Id;

        var analysis = sut.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().ContainSingle(c =>
            c.Kind == TaskSaveConfirmationKind.ElevateBlockerPriorities &&
            c.Message.Contains("Активный блокер") &&
            c.Message.Contains(critical.Name) &&
            !c.Message.Contains("Завершённый блокер"));

        sut.Save(TaskSaveConfirmations.None).Success.Should().BeFalse();

        var result = sut.Save(new TaskSaveConfirmations(ElevateBlockerPriorities: true));

        result.Success.Should().BeTrue();
        TaskRepo.GetById(blockedTask.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(activeBlocker.Id)!.PriorityId.Should().Be(critical.Id);
        TaskRepo.GetById(completedBlocker.Id)!.PriorityId.Should().Be(low.Id);
    }

    [Fact]
    public void InvertedConditionRequirement_DefaultsToTrue_AndSavesFalseWhenToggled()
    {
        var condition = ConditionRepo.GetOrCreate("Живу один");
        var task = new TaskItemBuilder().WithId(541).WithTitle("Уборка").WithStatus(TaskStatus.Blocked).Build();
        task.Conditions.Add(new() { TaskId = task.Id, ConditionId = condition.Id, RequireActive = true });
        TaskRepo.Add(task);
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(existingTask: TaskRepo.GetById(541)!);
        sut.ConditionRequirements.Should().ContainKey(condition.Id).WhoseValue.Should().BeTrue();

        sut.SetConditionRequirement(condition.Id, false);
        var result = sut.Save();

        result.Success.Should().BeTrue();
        Context.ChangeTracker.Clear();
        var saved = TaskRepo.GetById(541)!;
        saved.Conditions.Should().ContainSingle(c => c.ConditionId == condition.Id && !c.RequireActive);
        saved.Status.Should().Be(TaskStatus.Planned);
    }

    [Fact]
    public void Save_WhenTaskHasAppliedPriorityEscalation_SavesSuccessfullyWithoutValidationErrors()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var highPriority = priorities[0];
        var yesterday = TodoDay.Today.AddDays(-1).ToDateTime();

        var task = new TaskItemBuilder().WithId(801).WithTitle("Задача с применённым повышением").WithPriorityId(highPriority.Id).Build();
        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 901,
            TaskId = 801,
            TargetPriorityId = highPriority.Id,
            EscalationDate = yesterday,
            IsApplied = true
        });
        TaskRepo.Add(task);

        var sut = CreateState();
        sut.Initialize(task);
        sut.Task.Description = "Обновлённое описание";

        var analysis = sut.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().BeEmpty();

        var result = sut.Save();
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();

        var savedTask = TaskRepo.GetById(801)!;
        savedTask.Description.Should().Be("Обновлённое описание");
        savedTask.PriorityEscalations.Should().ContainSingle(e => e.IsApplied && e.TargetPriorityId == highPriority.Id);
    }

    [Fact]
    public void Save_WhenManuallyElevatingPriorityAboveUnappliedEscalation_RequestsConfirmationAndRemovesRedundantEscalation()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var highPriority = priorities[0];
        var mediumPriority = priorities[1];
        var lowPriority = priorities[2];
        var futureDate = TodoDay.Today.AddDays(5).ToDateTime();

        var task = new TaskItemBuilder().WithId(802).WithTitle("Задача с неприменённым повышением").WithPriorityId(lowPriority.Id).Build();
        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 902,
            TaskId = 802,
            TargetPriorityId = mediumPriority.Id,
            EscalationDate = futureDate,
            IsApplied = false
        });
        TaskRepo.Add(task);

        var sut = CreateState();
        sut.Initialize(task);
        sut.Task.PriorityId = highPriority.Id;

        var analysis = sut.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().ContainSingle(c =>
            c.Kind == TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations &&
            c.Message.Contains(mediumPriority.Name));

        sut.Save(TaskSaveConfirmations.None).Success.Should().BeFalse();
        TaskRepo.GetById(802)!.PriorityEscalations.Should().ContainSingle();

        var result = sut.Save(new TaskSaveConfirmations(RemoveRedundantUnappliedEscalations: true));
        result.Success.Should().BeTrue();

        var savedTask = TaskRepo.GetById(802)!;
        savedTask.PriorityId.Should().Be(highPriority.Id);
        savedTask.PriorityEscalations.Should().BeEmpty();
    }

    [Fact]
    public void Save_WhenBlockerCascadeEscalatedPriority_SavesWithoutErrors()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var medium = priorities[1];
        var low = priorities[2];

        var blocker = new TaskItemBuilder().WithId(804).WithTitle("Blocker Task").WithPriorityId(low.Id).Build();
        blocker.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 904,
            TaskId = 804,
            TargetPriorityId = medium.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });
        var blocked = new TaskItemBuilder().WithId(805).WithTitle("Blocked Task").WithPriorityId(critical.Id).Build();

        TaskRepo.Add(blocker);
        TaskRepo.Add(blocked);
        Context.TaskRelations.Add(new() { SourceTaskId = blocker.Id, TargetTaskId = blocked.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        PlannerService.NormalizeBlockerPriorities();

        var updatedBlocker = TaskRepo.GetById(804)!;
        updatedBlocker.PriorityId.Should().Be(critical.Id);
        updatedBlocker.PriorityEscalations.Should().ContainSingle(e => e.IsApplied && e.TargetPriorityId == medium.Id);

        var sut = CreateState();
        sut.Initialize(updatedBlocker);
        sut.AnalyzeBeforeSave().IsValid.Should().BeTrue();

        var result = sut.Save();
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();
    }

    [Fact]
    public void Save_WhenRepositoryThrows_PreservesEscalationsAndDoesNotFlipToEdit()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[^1];

        var failingRepo = Substitute.For<ITaskRepository>();
        failingRepo.GetTasksForAutocomplete().Returns([]);
        failingRepo.GetRecurringRelationRules().Returns([]);
        failingRepo.When(r => r.Add(Arg.Any<TaskItem>())).Do(_ => throw new InvalidOperationException("DB error"));

        TaskEditorState sut = new(
            failingRepo,
            SettingsRepo,
            PriorityRepo,
            TagRepo,
            ConditionRepo,
            _tagSessionService,
            PlannerService,
            NotificationService);

        sut.Initialize(initialTitle: "Задача с ошибкой");
        sut.Task.PriorityId = low.Id;
        sut.Escalations.Add(new EscalationDto
        {
            TargetPriorityId = high.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });
        sut.SetRecurring(true);

        var result = sut.Save();

        result.Success.Should().BeFalse();
        sut.IsEdit.Should().BeFalse();
        sut.Escalations.Should().ContainSingle("неудавшееся сохранение в БД не должно очищать Escalations в состоянии редактора");
    }

    [Fact]
    public void Save_WhenNewTaskSucceeds_TransitionsToEditModeForSubsequentSaves()
    {
        var sut = CreateState();
        sut.Initialize(initialTitle: "Первое сохранение");
        sut.IsEdit.Should().BeFalse();

        var first = sut.Save();
        first.Success.Should().BeTrue();
        first.IsEdit.Should().BeFalse();
        sut.IsEdit.Should().BeTrue();

        sut.Task.Title = "Второе сохранение";
        var second = sut.Save();
        second.Success.Should().BeTrue();
        second.IsEdit.Should().BeTrue();

        TaskRepo.GetAll().Count(t => t.Title is "Первое сохранение" or "Второе сохранение").Should().Be(1);
        TaskRepo.GetById(sut.Task.Id)!.Title.Should().Be("Второе сохранение");
    }

    [Fact]
    public void Save_WhenOpenedFromOverduePanel_DoesNotNormalizeOrResetOtherOverdueTasks()
    {
        var settings = SettingsRepo.GetUserSettings();
        settings.AutoDistributeEnabled = true;
        SettingsRepo.UpdateSettings(settings);

        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[^1];
        var yesterday = TodoDay.Today.Yesterday.ToDateTime();
        var tomorrow = TodoDay.Today.Tomorrow.ToDateTime();

        var editedOverdue = new TaskItemBuilder()
            .WithId(910)
            .WithTitle("Редактируемая просрочка")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var otherOverdue = new TaskItemBuilder()
            .WithId(911)
            .WithTitle("Другая просрочка")
            .WithScheduledDate(yesterday, DateSource.Manual)
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned)
            .Build();
        var blocker = new TaskItemBuilder()
            .WithId(912)
            .WithTitle("Прямой блокер")
            .WithPriorityId(low.Id)
            .WithStatus(TaskStatus.Planned)
            .Build();

        TaskRepo.Add(editedOverdue);
        TaskRepo.Add(otherOverdue);
        TaskRepo.Add(blocker);
        Context.TaskRelations.Add(new TaskRelation
        {
            SourceTaskId = blocker.Id,
            TargetTaskId = editedOverdue.Id,
            Type = RelationType.Blocks
        });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(editedOverdue.Id)!, openedFromOverduePanel: true);
        sut.SetScheduledDate(tomorrow);
        sut.Task.PriorityId = high.Id;

        var result = sut.Save(new TaskSaveConfirmations(ElevateBlockerPriorities: true));

        result.Success.Should().BeTrue();
        Context.ChangeTracker.Clear();

        var savedEdited = TaskRepo.GetById(editedOverdue.Id)!;
        savedEdited.ScheduledDate.Should().Be(tomorrow);
        savedEdited.PriorityId.Should().Be(high.Id);

        // Прямая зависимость обновлена
        TaskRepo.GetById(blocker.Id)!.PriorityId.Should().Be(high.Id);

        // Другая просроченная задача не сброшена и не перераспределена
        var savedOther = TaskRepo.GetById(otherOverdue.Id)!;
        savedOther.ScheduledDate.Should().Be(yesterday);
        savedOther.DateSource.Should().Be(DateSource.Manual);
    }

    [Fact]
    public void AnalyzeBeforeSave_WeekDaysRecurrenceWithoutSelectedDays_FailsValidation_AndCannotUnselectLastDay()
    {
        var sut = CreateState();
        sut.Initialize(initialTitle: "Повтор по дням");
        sut.SetRecurring(true);
        sut.Task.RecurrenceType = RecurrenceType.WeekDays;
        sut.Task.RecurrenceWeekDays = 0;

        var analysis = sut.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeFalse();
        analysis.ValidationErrors.Should().Contain(e => e.Contains("день недели"));

        sut.Save().Success.Should().BeFalse();

        // Выбираем один день и пытаемся снять последний — запрещено
        RecurrenceEditorModule.ToggleWeekDay(sut.Task, 1, true).Should().BeTrue();
        RecurrenceEditorModule.IsLastSelectedWeekDay(sut.Task, 1).Should().BeTrue();
        RecurrenceEditorModule.ToggleWeekDay(sut.Task, 1, false).Should().BeFalse();
        RecurrenceEditorModule.IsWeekDaySelected(sut.Task, 1).Should().BeTrue();

        // Добавляем второй день — теперь первый можно снять
        RecurrenceEditorModule.ToggleWeekDay(sut.Task, 2, true).Should().BeTrue();
        RecurrenceEditorModule.IsLastSelectedWeekDay(sut.Task, 1).Should().BeFalse();
        RecurrenceEditorModule.ToggleWeekDay(sut.Task, 1, false).Should().BeTrue();
        sut.AnalyzeBeforeSave().IsValid.Should().BeTrue();
    }

    [Fact]
    public void AnalyzeBeforeSave_BlockerPriorityElevation_ListsTransitiveActiveBlockers_AndSkipsAlreadyHigherOrInactive()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0];
        var medium = priorities[1];
        var low = priorities[^1];

        var upstreamBlocker = new TaskItemBuilder().WithId(920).WithTitle("Корневой блокер").WithPriorityId(low.Id).WithStatus(TaskStatus.Planned).Build();
        var directBlocker = new TaskItemBuilder().WithId(921).WithTitle("Прямой блокер").WithPriorityId(medium.Id).WithStatus(TaskStatus.Blocked).Build();
        var alreadyHighBlocker = new TaskItemBuilder().WithId(922).WithTitle("Уже важный блокер").WithPriorityId(critical.Id).WithStatus(TaskStatus.Planned).Build();
        var target = new TaskItemBuilder().WithId(923).WithTitle("Целевая").WithPriorityId(low.Id).WithStatus(TaskStatus.Blocked).Build();

        Context.Tasks.AddRange(upstreamBlocker, directBlocker, alreadyHighBlocker, target);
        Context.TaskRelations.AddRange(
            new TaskRelation { SourceTaskId = upstreamBlocker.Id, TargetTaskId = directBlocker.Id, Type = RelationType.Blocks },
            new TaskRelation { SourceTaskId = directBlocker.Id, TargetTaskId = target.Id, Type = RelationType.Blocks },
            new TaskRelation { SourceTaskId = alreadyHighBlocker.Id, TargetTaskId = target.Id, Type = RelationType.Blocks });
        Context.SaveChanges();
        Context.ChangeTracker.Clear();

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(target.Id)!);
        sut.Task.PriorityId = critical.Id;

        var analysis = sut.AnalyzeBeforeSave();
        var conf = analysis.Confirmations.Should().ContainSingle(c => c.Kind == TaskSaveConfirmationKind.ElevateBlockerPriorities).Subject;
        conf.AffectedBlockerTitles.Should().Contain("Прямой блокер");
        conf.AffectedBlockerTitles.Should().Contain("Корневой блокер");
        conf.AffectedBlockerTitles.Should().NotContain("Уже важный блокер");
        conf.Message.Should().Contain(critical.Name);
    }

    [Fact]
    public void RelationValidator_FormatsExactBlockerAndBlockedTitlesAndPriorities()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[^1];

        var blocker = new TaskItemBuilder().WithId(930).WithTitle("Подготовить отчёт").WithPriorityId(low.Id).WithStatus(TaskStatus.Planned).Build();
        var blocked = new TaskItemBuilder().WithId(931).WithTitle("Отправить клиенту").WithPriorityId(high.Id).WithStatus(TaskStatus.Blocked).Build();

        var relations = new List<RelationDto>
        {
            new() { Type = RelationType.Blocks, TargetTask = blocked }
        };

        var result = FlowFocus.Presentation.Editor.Validators.RelationValidator.ValidateRelations(relations, blocker, priorities);
        result.IsValid.Should().BeFalse();
        result.Errors.Should().ContainSingle().Which.Should().Be(
            $"Приоритет блокирующей задачи «Подготовить отчёт» ({low.Name}) ниже приоритета блокируемой задачи «Отправить клиенту» ({high.Name})");

        // Если приоритет блокера не ниже блокируемой — ошибки нет
        blocker.PriorityId = high.Id;
        FlowFocus.Presentation.Editor.Validators.RelationValidator.ValidateRelations(relations, blocker, priorities)
            .IsValid.Should().BeTrue();
    }

    [Fact]
    public void HasUnsavedChanges_TracksModificationsAndResetsOnRevertOrSave()
    {
        var existing = new TaskItemBuilder().WithId(940).WithTitle("Исходная").WithDescription("Описание").Build();
        TaskRepo.Add(existing);

        var sut = CreateState();
        sut.Initialize(TaskRepo.GetById(existing.Id)!);
        sut.HasUnsavedChanges.Should().BeFalse();

        sut.Task.Title = "Изменённая";
        sut.HasUnsavedChanges.Should().BeTrue();

        sut.Task.Title = "Исходная";
        sut.HasUnsavedChanges.Should().BeFalse();

        sut.Task.Description = "Новое описание";
        sut.HasUnsavedChanges.Should().BeTrue();

        sut.Save().Success.Should().BeTrue();
        sut.HasUnsavedChanges.Should().BeFalse();
    }
}
