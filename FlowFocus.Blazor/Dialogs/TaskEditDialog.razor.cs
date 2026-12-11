using FlowFocus.Core.Models;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.Models;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace FlowFocus.Blazor.Dialogs;

public partial class TaskEditDialog
{
    [Inject] public TaskEditorState Editor { get; set; } = null!;
    [Inject] public ISnackbar Snackbar { get; set; } = null!;
    [Inject] public IDialogService DialogService { get; set; } = null!;

    [CascadingParameter] IMudDialogInstance MudDialog { get; set; } = null!;

    [Parameter] public TaskItem? ExistingTask { get; set; }
    [Parameter] public string? InitialTitle { get; set; }

    private bool _isFormValid;

    protected override void OnInitialized()
    {
        Editor.Initialize(ExistingTask, InitialTitle);
    }

    private Task OnTagAdded(Tag tag)
    {
        Editor.AddTag(tag);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnTagRemoved(Tag tag)
    {
        Editor.RemoveTag(tag);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnConditionAdded(ExternalCondition condition)
    {
        Editor.AddCondition(condition);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnConditionRemoved(ExternalCondition condition)
    {
        Editor.RemoveCondition(condition);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnConditionRequirementChanged((int ConditionId, bool RequireActive) change)
    {
        Editor.SetConditionRequirement(change.ConditionId, change.RequireActive);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnSubtasksChanged(List<SubtaskDto> newSubtasks)
    {
        Editor.SetSubtasks(newSubtasks);
        return InvokeAsync(StateHasChanged);
    }

    private Task OnRelationRemoveRequested(RelationDto? relation)
    {
        Editor.RemoveRelation(relation);
        return InvokeAsync(StateHasChanged);
    }

    private void OnScheduledDateChanged(DateTime? value)
    {
        Editor.SetScheduledDate(value);
    }

    private Task OnRecurringChanged(bool isRecurring)
    {
        Editor.SetRecurring(isRecurring);
        return InvokeAsync(StateHasChanged);
    }

    private bool _isSaving;

    private async Task SaveTask()
    {
        if (_isSaving) return;
        _isSaving = true;

        try
        {
            var analysis = Editor.AnalyzeBeforeSave();
            if (!analysis.IsValid)
            {
                ShowValidationErrors(analysis.ValidationErrors);
                return;
            }

            var confirmRecurring = false;
            var confirmRedundant = false;
            var confirmRetroactive = false;

            foreach (var confirmation in analysis.Confirmations)
            {
                var confirmed = await DialogService.ShowMessageBox(
                    confirmation.Title,
                    confirmation.Message,
                    yesText: confirmation.ConfirmText,
                    cancelText: confirmation.CancelText);

                if (confirmed != true)
                {
                    return;
                }

                switch (confirmation.Kind)
                {
                    case TaskSaveConfirmationKind.RemoveRecurringUnappliedEscalations:
                        confirmRecurring = true;
                        break;
                    case TaskSaveConfirmationKind.RemoveRedundantUnappliedEscalations:
                        confirmRedundant = true;
                        break;
                    case TaskSaveConfirmationKind.CompleteRetroactively:
                        confirmRetroactive = true;
                        break;
                }
            }

            var result = Editor.Save(new TaskSaveConfirmations(
                RemoveRecurringUnappliedEscalations: confirmRecurring,
                RemoveRedundantUnappliedEscalations: confirmRedundant,
                CompleteRetroactively: confirmRetroactive));

            if (result.Warnings != null)
            {
                foreach (var warning in result.Warnings)
                {
                    Snackbar.Add(warning, Severity.Error);
                }
            }

            if (result.ValidationErrors is { Count: > 0 })
            {
                ShowValidationErrors(result.ValidationErrors);
                return;
            }

            if (!result.Success)
            {
                Snackbar.Add(result.ErrorMessage ?? "Ошибка сохранения задачи", Severity.Error);
                return;
            }

            var successMessage = (result.IsEdit, result.CompletedRetroactively) switch
            {
                (true, true) => "Задача обновлена и завершена",
                (false, true) => "Задача создана и завершена",
                (true, false) => "Задача обновлена",
                (false, false) => "Задача создана"
            };

            Snackbar.Add(successMessage, Severity.Success);
            await InvokeAsync(() =>
            {
                MudDialog.Close(DialogResult.Ok(result.SavedTask));
                return Task.CompletedTask;
            });
        }
        finally
        {
            _isSaving = false;
        }
    }

    private void ShowValidationErrors(IReadOnlyList<string> errors)
    {
        foreach (var error in errors)
        {
            Snackbar.Add(error, Severity.Warning);
        }
    }

    private void Cancel()
    {
        MudDialog.Cancel();
    }
}
