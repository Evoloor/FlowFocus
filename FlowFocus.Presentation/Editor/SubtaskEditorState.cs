using FlowFocus.Core.Enums;
using FlowFocus.Presentation.Models;

namespace FlowFocus.Presentation.Editor;

public sealed record SubtaskSaveResult(
    bool Success,
    SubtaskDto? Subtask,
    IReadOnlyList<string> ValidationErrors);

/// <summary>
/// Состояние черновика и валидация редактора подзадачи.
/// </summary>
public sealed class SubtaskEditorState
{
    public SubtaskDto Subtask { get; private set; } = new();
    public int? EstimatedValue { get; set; }
    public TimeFormat TimeFormat { get; set; } = TimeFormat.Minutes;
    public bool IsEdit { get; private set; }

    public void Initialize(SubtaskDto? existingSubtask = null, string? initialTitle = null)
    {
        IsEdit = existingSubtask != null;

        if (existingSubtask != null)
        {
            Subtask = new SubtaskDto
            {
                Id = existingSubtask.Id,
                Title = existingSubtask.Title,
                Description = existingSubtask.Description,
                HideUnderSpoiler = existingSubtask.HideUnderSpoiler,
                IsFavorite = existingSubtask.IsFavorite,
                Interest = existingSubtask.Interest,
                Complexity = existingSubtask.Complexity,
                EstimatedMinutes = existingSubtask.EstimatedMinutes,
                Status = existingSubtask.Status,
                CompletedDate = existingSubtask.CompletedDate,
                IsDeleted = existingSubtask.IsDeleted
            };
        }
        else
        {
            Subtask = new SubtaskDto
            {
                Title = initialTitle ?? string.Empty
            };
        }

        (EstimatedValue, TimeFormat) = EstimatedTimeConverter.FromMinutes(Subtask.EstimatedMinutes);
    }

    public IReadOnlyList<string> Validate()
    {
        return string.IsNullOrWhiteSpace(Subtask.Title)
            ? ["Название обязательно"]
            : [];
    }

    public SubtaskSaveResult BuildResult()
    {
        var errors = Validate();
        if (errors.Count > 0)
        {
            return new SubtaskSaveResult(false, null, errors);
        }

        Subtask.EstimatedMinutes = EstimatedTimeConverter.ToMinutes(EstimatedValue, TimeFormat);
        return new SubtaskSaveResult(true, Subtask, []);
    }

    public static bool TryAddDraft(List<SubtaskDto> subtasks, string? rawTitle)
    {
        if (string.IsNullOrWhiteSpace(rawTitle)) return false;
        subtasks.Add(new SubtaskDto { Title = rawTitle.Trim() });
        return true;
    }

    public static void RemoveDraft(List<SubtaskDto> subtasks, SubtaskDto dto)
    {
        if (dto.Id is > 0)
        {
            dto.IsDeleted = true;
        }
        else
        {
            subtasks.Remove(dto);
        }
    }

    public static bool ReplaceDraft(List<SubtaskDto> subtasks, SubtaskDto original, SubtaskDto updated)
    {
        var index = subtasks.IndexOf(original);
        if (index < 0) return false;
        subtasks[index] = updated;
        return true;
    }
}
