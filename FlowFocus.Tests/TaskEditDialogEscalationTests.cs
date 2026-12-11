using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Editor.Validators;
using FlowFocus.Presentation.Models;
using FlowFocus.Tests.Builders;
using FluentAssertions;
using NSubstitute;

namespace FlowFocus.Tests;

public class TaskEditDialogEscalationTests : IntegrationTestBase
{
    private readonly ITagSessionService _tagSessionService;

    public TaskEditDialogEscalationTests()
    {
        _tagSessionService = Substitute.For<ITagSessionService>();
        _tagSessionService.GetSuggestedTags(Arg.Any<int>()).Returns([]);
        _tagSessionService.GetSuggestedConditions(Arg.Any<int>()).Returns([]);
    }

    private TaskEditorState CreateEditorState()
    {
        return new TaskEditorState(
            TaskRepo,
            SettingsRepo,
            PriorityRepo,
            TagRepo,
            ConditionRepo,
            _tagSessionService,
            PlannerService,
            NotificationService);
    }

    [Fact]
    public void TaskEditorState_WhenTaskHasAppliedPriorityEscalation_SavesSuccessfullyWithoutValidationErrors()
    {
        // Arrange: Задача, у которой приоритет уже повысился до High (Order 1), и есть сработавшая эскалация
        var priorities = PriorityRepo.GetAllOrdered();
        var highPriority = priorities[0]; // Наивысший
        var yesterday = TodoDay.Today.AddDays(-1).ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(801)
            .WithTitle("Задача с уже применённым повышением")
            .WithPriorityId(highPriority.Id)
            .Build();

        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 901,
            TaskId = 801,
            TargetPriorityId = highPriority.Id,
            EscalationDate = yesterday,
            IsApplied = true
        });

        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(task);

        // Act: Пользователь редактирует только описание задачи и сохраняет
        editor.Task.Description = "Обновлённое описание";
        var analysis = editor.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().BeEmpty();

        var result = editor.Save();

        // Assert: Сохранение успешно, нет предупреждений валидации
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();

        var savedTask = TaskRepo.GetById(801);
        savedTask.Should().NotBeNull();
        savedTask!.Description.Should().Be("Обновлённое описание");
        savedTask.PriorityEscalations.Should().ContainSingle(e => e.IsApplied && e.TargetPriorityId == highPriority.Id);
    }

    [Fact]
    public void TaskEditorState_WhenManuallyElevatingPriorityAboveUnappliedEscalation_RequestsConfirmationAndRemovesRedundantEscalation()
    {
        // Arrange: Задача с низким приоритетом и неприменённым повышением до Medium
        var priorities = PriorityRepo.GetAllOrdered();
        var highPriority = priorities[0];    // Order 0
        var mediumPriority = priorities[1];  // Order 1
        var lowPriority = priorities[2];     // Order 2
        var futureDate = TodoDay.Today.AddDays(5).ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(802)
            .WithTitle("Задача с неприменённым повышением")
            .WithPriorityId(lowPriority.Id)
            .Build();

        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 902,
            TaskId = 802,
            TargetPriorityId = mediumPriority.Id,
            EscalationDate = futureDate,
            IsApplied = false
        });

        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(task);

        // Act: Пользователь вручную повышает приоритет задачи до High (Order 0, выше чем Medium Order 1)
        editor.Task.PriorityId = highPriority.Id;

        var analysis = editor.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();
        analysis.Confirmations.Should().ContainSingle(c =>
            c.Kind == TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations &&
            c.Title.Contains("Удаление неактуальных повышений") &&
            c.Message.Contains(mediumPriority.Name) &&
            c.ConfirmText == "Продолжить" &&
            c.CancelText == "Отмена");

        var result = editor.Save(new TaskSaveConfirmations(RemoveRedundantUnappliedEscalations: true));

        // Assert: Неактуальное правило удалено, сохранение успешно
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();

        var savedTask = TaskRepo.GetById(802);
        savedTask.Should().NotBeNull();
        savedTask!.PriorityId.Should().Be(highPriority.Id);
        savedTask.PriorityEscalations.Should().BeEmpty();
    }

    [Fact]
    public void TaskEditorState_WhenManuallyElevatingPriorityAboveUnappliedEscalation_WithoutConfirmation_DoesNotSaveAndRetainsEscalation()
    {
        // Arrange
        var priorities = PriorityRepo.GetAllOrdered();
        var highPriority = priorities[0];
        var mediumPriority = priorities[1];
        var lowPriority = priorities[2];
        var futureDate = TodoDay.Today.AddDays(5).ToDateTime();

        var task = new TaskItemBuilder()
            .WithId(803)
            .WithTitle("Задача для отмены")
            .WithPriorityId(lowPriority.Id)
            .Build();

        task.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 903,
            TaskId = 803,
            TargetPriorityId = mediumPriority.Id,
            EscalationDate = futureDate,
            IsApplied = false
        });

        TaskRepo.Add(task);

        var editor = CreateEditorState();
        editor.Initialize(task);

        // Act: Меняем приоритет на High, подтверждение не дано
        editor.Task.PriorityId = highPriority.Id;

        var analysis = editor.AnalyzeBeforeSave();
        analysis.Confirmations.Should().ContainSingle(c =>
            c.Kind == TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations);

        var result = editor.Save(TaskSaveConfirmations.None);

        // Assert: В базе приоритет не поменялся, правило сохранено
        result.Success.Should().BeFalse();

        var savedTask = TaskRepo.GetById(803);
        savedTask!.PriorityId.Should().Be(lowPriority.Id);
        savedTask.PriorityEscalations.Should().ContainSingle(e => e.TargetPriorityId == mediumPriority.Id);
    }

    [Fact]
    public void TaskEditorState_WhenBlockerCascadeEscalatedPriority_SavesWithoutErrors()
    {
        // Arrange: Блокирующая задача B и блокируемая задача A
        var priorities = PriorityRepo.GetAllOrdered();
        var critical = priorities[0]; // Order 0
        var medium = priorities[1];   // Order 1
        var low = priorities[2];      // Order 2

        var blocker = new TaskItemBuilder()
            .WithId(804)
            .WithTitle("Blocker Task")
            .WithPriorityId(low.Id)
            .Build();

        blocker.PriorityEscalations.Add(new PriorityEscalation
        {
            Id = 904,
            TaskId = 804,
            TargetPriorityId = medium.Id,
            EscalationDate = TodoDay.Today.AddDays(3).ToDateTime(),
            IsApplied = false
        });

        var blocked = new TaskItemBuilder()
            .WithId(805)
            .WithTitle("Blocked Task")
            .WithPriorityId(critical.Id)
            .Build();

        TaskRepo.Add(blocker);
        TaskRepo.Add(blocked);
        Context.TaskRelations.Add(new() { SourceTaskId = blocker.Id, TargetTaskId = blocked.Id, Type = RelationType.Blocks });
        Context.SaveChanges();

        // Act 1: Планировщик каскадно повышает приоритет блокера
        PlannerService.NormalizeBlockerPriorities();

        var updatedBlocker = TaskRepo.GetById(804);
        updatedBlocker!.PriorityId.Should().Be(critical.Id);
        // Неприменённое правило до Medium должно быть помечено IsApplied = true
        updatedBlocker.PriorityEscalations.Should().ContainSingle(e => e.IsApplied && e.TargetPriorityId == medium.Id);

        // Act 2: Открываем блокер в TaskEditorState и сохраняем
        var editor = CreateEditorState();
        editor.Initialize(updatedBlocker);

        var analysis = editor.AnalyzeBeforeSave();
        analysis.IsValid.Should().BeTrue();

        var result = editor.Save();

        // Assert: Сохранение прошло без ошибок валидации
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeNullOrEmpty();
    }

    [Fact]
    public void EscalationValidator_AllowsAppliedEscalationsEvenWithPastDateOrEqualPriority()
    {
        // Arrange
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];

        var task = new TaskItem { PriorityId = high.Id };

        List<EscalationDto> escalations =
        [
            new()
            {
                Id = 1,
                TargetPriorityId = high.Id,
                EscalationDate = TodoDay.Today.AddDays(-2).ToDateTime(),
                IsApplied = true
            }
        ];

        // Act
        var result = EscalationValidator.ValidateEscalations(escalations, task, priorities);

        // Assert
        result.IsValid.Should().BeTrue();
        result.Errors.Should().BeEmpty();
    }

    [Fact]
    public void EscalationValidator_RejectsUnappliedEscalationsWithPastDateOrLowerEqualPriority()
    {
        // Arrange
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];

        var task = new TaskItem { PriorityId = high.Id };

        List<EscalationDto> escalations =
        [
            new()
            {
                Id = 1,
                TargetPriorityId = high.Id,
                EscalationDate = TodoDay.Today.AddDays(-2).ToDateTime(),
                IsApplied = false
            }
        ];

        // Act
        var result = EscalationValidator.ValidateEscalations(escalations, task, priorities);

        // Assert
        result.IsValid.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void EscalationValidator_RejectsUnappliedEscalationOnToday()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[2];

        var task = new TaskItem { PriorityId = low.Id };
        List<EscalationDto> escalations =
        [
            new()
            {
                TargetPriorityId = high.Id,
                EscalationDate = TodoDay.Today.ToDateTime(),
                IsApplied = false
            }
        ];

        var result = EscalationValidator.ValidateEscalations(escalations, task, priorities);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
    }

    [Fact]
    public void EscalationValidator_RejectsUnappliedEscalationWithNullDate()
    {
        var priorities = PriorityRepo.GetAllOrdered();
        var high = priorities[0];
        var low = priorities[2];

        var task = new TaskItem { PriorityId = low.Id };
        List<EscalationDto> escalations =
        [
            new()
            {
                TargetPriorityId = high.Id,
                EscalationDate = null,
                IsApplied = false
            }
        ];

        var result = EscalationValidator.ValidateEscalations(escalations, task, priorities);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().NotBeEmpty();
    }
}
