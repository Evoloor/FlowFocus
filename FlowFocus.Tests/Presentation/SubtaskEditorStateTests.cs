using FlowFocus.Core.Enums;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Models;
using FluentAssertions;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests.Presentation;

public class SubtaskEditorStateTests
{
    [Fact]
    public void Initialize_NewSubtask_UsesInitialTitleAndDefaults()
    {
        SubtaskEditorState sut = new();

        sut.Initialize(initialTitle: "Черновик");

        sut.IsEdit.Should().BeFalse();
        sut.Subtask.Title.Should().Be("Черновик");
        sut.EstimatedValue.Should().BeNull();
        sut.TimeFormat.Should().Be(TimeFormat.Minutes);
    }

    [Fact]
    public void Initialize_ExistingSubtask_ClonesWithoutMutatingSource_AndConvertsTime()
    {
        SubtaskDto source = new()
        {
            Id = 12,
            Title = "Исходная",
            Description = "Описание",
            HideUnderSpoiler = true,
            IsFavorite = true,
            Interest = 8,
            Complexity = 40,
            EstimatedMinutes = 120,
            Status = TaskStatus.Completed,
            CompletedDate = new DateTime(2026, 5, 1)
        };

        SubtaskEditorState sut = new();
        sut.Initialize(source);

        sut.IsEdit.Should().BeTrue();
        sut.EstimatedValue.Should().Be(2);
        sut.TimeFormat.Should().Be(TimeFormat.Hours);

        sut.Subtask.Title = "Изменённая";
        sut.EstimatedValue = 45;
        sut.TimeFormat = TimeFormat.Minutes;

        source.Title.Should().Be("Исходная");
        source.EstimatedMinutes.Should().Be(120);

        var result = sut.BuildResult();
        result.Success.Should().BeTrue();
        result.ValidationErrors.Should().BeEmpty();
        result.Subtask.Should().NotBeNull();
        result.Subtask!.Id.Should().Be(12);
        result.Subtask.Title.Should().Be("Изменённая");
        result.Subtask.EstimatedMinutes.Should().Be(45);
        result.Subtask.HideUnderSpoiler.Should().BeTrue();
        result.Subtask.IsFavorite.Should().BeTrue();
        result.Subtask.Status.Should().Be(TaskStatus.Completed);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BuildResult_WithBlankTitle_FailsValidation(string title)
    {
        SubtaskEditorState sut = new();
        sut.Initialize(initialTitle: title);

        var result = sut.BuildResult();

        result.Success.Should().BeFalse();
        result.Subtask.Should().BeNull();
        result.ValidationErrors.Should().ContainSingle().Which.Should().Contain("Название");
    }
}
