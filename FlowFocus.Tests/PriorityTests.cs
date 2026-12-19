using FluentAssertions;
using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Validation;
using FlowFocus.Tests.Builders;
using JetBrains.Annotations;

namespace FlowFocus.Tests;

/// <summary>
/// Domain unit tests for priority system behavior, default configurations, reordering, escalation rules, and limits.
/// </summary>
[UsedImplicitly]
[Trait("Category", "Priority")]
[Collection("StaticState")]
public class PriorityTests : IntegrationTestBase
{
    [Fact]
    public void LoadDefaultConfiguration_ReturnsStrictlyFiveBasePriorities()
    {
        // Act
        var priorities = PriorityRepo.GetAllOrdered();

        // Assert
        priorities.Should().HaveCount(expected: 5);
        priorities.Select(selector: p => p.Name).Should().ContainInConsecutiveOrder(expected: ["Критический", "Высокий", "Средний", "Низкий", "Фоновый"]);
        priorities.Select(selector: p => p.Color).Should().ContainInConsecutiveOrder(expected: ["#FF4444", "#FF8C00", "#FFD700", "#4CAF50", "#2196F3"]);
    }

    [Fact]
    public void UpdatePriorityProperties_ReturnsUpdatedNameAndColorFromRepository()
    {
        // Arrange
        var priority = PriorityRepo.GetAllOrdered().First();

        PriorityLevel updatedPriority = new()
        {
            Id = priority.Id,
            Order = priority.Order,
            Name = "Срочный блокер",
            Color = "#FF0055"
        };

        // Act
        PriorityRepo.Update(entity: updatedPriority);
        var result = PriorityRepo.GetById(id: priority.Id);

        // Assert
        result.Should().NotBeNull();
        result!.Name.Should().Be(expected: "Срочный блокер");
        result.Color.Should().Be(expected: "#FF0055");
    }

    [Fact]
    public void DragAndDropReorder_RecalculatesOrderIndicesAndComparisons()
    {
        // Arrange
        var initialPriorities = PriorityRepo.GetAllOrdered();

        List<int> reorderedIds =
        [
            initialPriorities[index: 4].Id, // Move Background (5) to first position
            initialPriorities[index: 0].Id,
            initialPriorities[index: 1].Id,
            initialPriorities[index: 2].Id,
            initialPriorities[index: 3].Id
        ];

        // Act
        PriorityRepo.Reorder(orderedIds: reorderedIds);
        var result = PriorityRepo.GetAllOrdered();

        // Assert
        result.First().Id.Should().Be(expected: initialPriorities[index: 4].Id);
        result.First().Order.Should().Be(expected: 1);
    }

    [Fact]
    public void AddingMoreThan20Priorities_BlocksOperationAtLimit()
    {
        // Arrange
        for (var i = 6; i <= 20; i++)
        {
            PriorityRepo.Add(entity: new PriorityLevelBuilder().WithId(id: i).WithOrder(order: i).WithName(name: $"Priority {i}").Build());
        }

        // Act: Attempt to add 21st priority
        var act = () => PriorityRepo.Add(entity: new PriorityLevelBuilder().WithId(id: 21).WithOrder(order: 21).WithName(name: "Priority 21").Build());

        // Assert: System must block 21st priority addition
        act.Should().Throw<InvalidOperationException>()
           .WithMessage(expectedWildcardPattern: "*20*");
    }

    [Fact]
    public void AddEscalationRuleToLowerOrEqualPriority_ThrowsValidationError()
    {
        // Arrange
        var currentPriority = PriorityLevelBuilder.High;   // Order 2
        var targetPriority = PriorityLevelBuilder.Medium; // Order 3 (Lower)

        // Act: Call real domain validator
        var act = () => TaskItemValidator.ValidateEscalationRule(currentPriority: currentPriority, targetPriority: targetPriority);

        // Assert
        act.Should().Throw<InvalidOperationException>()
           .WithMessage(expectedWildcardPattern: "*более высоких приоритетов*");
    }

    [Fact]
    public void ActualizePriorities_ElevatesPriorityWhenEscalationDateReached()
    {
        // Arrange
        var priorities = Context.Priorities.OrderBy(keySelector: p => p.Order).ToList();
        var criticalPriority = priorities[index: 0];
        var lowPriority = priorities[index: 3];

        var today = TodoDay.Today.ToDateTime();
        PriorityEscalation escalation = new()
        {
            TaskId = 500,
            TargetPriorityId = criticalPriority.Id,
            TargetPriority = criticalPriority,
            EscalationDate = today,
            IsApplied = false
        };

        var task = new TaskItemBuilder()
            .WithId(id: 500)
            .WithPriorityId(priorityId: lowPriority.Id)
            .Build();
        task.PriorityEscalations.Add(item: escalation);

        Context.Tasks.Add(entity: task);
        Context.SaveChanges();

        // Act: Call application service method
        PlannerService.ActualizePriorities();
        TaskRepo.SaveChanges();

        // Assert: Inspect persistent state in task repository
        var updatedTask = TaskRepo.GetById(id: task.Id);
        updatedTask.Should().NotBeNull();
        updatedTask!.PriorityId.Should().Be(expected: criticalPriority.Id);
    }

    [Fact]
    public void ActualizePriorities_DoesNotDowngrade_WhenCurrentPriorityIsAlreadyHigher()
    {
        // Arrange
        var priorities = Context.Priorities.OrderBy(p => p.Order).ToList();
        var criticalPriority = priorities[0];
        var mediumPriority = priorities[2];

        var today = TodoDay.Today.ToDateTime();
        var task = new TaskItemBuilder()
            .WithId(501)
            .WithPriorityId(criticalPriority.Id)
            .Build();
        task.PriorityEscalations.Add(new PriorityEscalation
        {
            TaskId = 501,
            TargetPriorityId = mediumPriority.Id,
            TargetPriority = mediumPriority,
            EscalationDate = today,
            IsApplied = false
        });

        TaskRepo.Add(task);

        // Act
        PlannerService.ActualizePriorities();

        // Assert: Priority stays Critical, escalation is marked applied
        var updatedTask = TaskRepo.GetById(501);
        updatedTask.Should().NotBeNull();
        updatedTask!.PriorityId.Should().Be(criticalPriority.Id);
        updatedTask.PriorityEscalations.Should().ContainSingle(e => e.IsApplied);
    }

    [Fact]
    public void ActualizePriorities_ReturnsAppliedEscalations_OnlyWhenPriorityActuallyRaised()
    {
        // Arrange
        var priorities = Context.Priorities.OrderBy(p => p.Order).ToList();
        var criticalPriority = priorities[0];
        var highPriority = priorities[1];
        var lowPriority = priorities[3];
        var today = TodoDay.Today.ToDateTime();

        var raisedTask = new TaskItemBuilder()
            .WithId(502)
            .WithTitle("Подготовить отчёт")
            .WithPriorityId(lowPriority.Id)
            .Build();
        raisedTask.PriorityEscalations.Add(new PriorityEscalation
        {
            TaskId = 502,
            TargetPriorityId = highPriority.Id,
            EscalationDate = today,
            IsApplied = false
        });

        var alreadyHigherTask = new TaskItemBuilder()
            .WithId(503)
            .WithTitle("Уже критичная")
            .WithPriorityId(criticalPriority.Id)
            .Build();
        alreadyHigherTask.PriorityEscalations.Add(new PriorityEscalation
        {
            TaskId = 503,
            TargetPriorityId = highPriority.Id,
            EscalationDate = today,
            IsApplied = false
        });

        var futureTask = new TaskItemBuilder()
            .WithId(504)
            .WithTitle("Будущее повышение")
            .WithPriorityId(lowPriority.Id)
            .Build();
        futureTask.PriorityEscalations.Add(new PriorityEscalation
        {
            TaskId = 504,
            TargetPriorityId = criticalPriority.Id,
            EscalationDate = today.AddDays(2),
            IsApplied = false
        });

        TaskRepo.Add(raisedTask);
        TaskRepo.Add(alreadyHigherTask);
        TaskRepo.Add(futureTask);

        // Act
        var applied = PlannerService.ActualizePriorities();

        // Assert
        applied.Should().ContainSingle();
        applied[0].TaskId.Should().Be(raisedTask.Id);
        applied[0].TaskTitle.Should().Be("Подготовить отчёт");
        applied[0].TargetPriorityId.Should().Be(highPriority.Id);
        applied[0].TargetPriorityName.Should().Be(highPriority.Name);

        // Повторный вызов не возвращает уже применённые повышения
        PlannerService.ActualizePriorities().Should().BeEmpty();
    }
}
