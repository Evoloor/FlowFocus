using FlowFocus.Core.Models;
using FlowFocus.Presentation.UseCases;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using MudBlazor;

namespace FlowFocus.Blazor.EditDialogContents;

public abstract class LabelInputBase<TLabel> : ComponentBase where TLabel : TaskLabelBase
{
    [Parameter] public List<TLabel> SuggestedLabels { get; set; } = [];
    [Parameter] public List<TLabel> SelectedLabels { get; set; } = [];
    [Parameter] public HashSet<int> SelectedLabelIds { get; set; } = [];
    [Parameter] public EventCallback<TLabel> OnLabelAdded { get; set; }
    [Parameter] public EventCallback<TLabel> OnLabelRemoved { get; set; }

    protected string NewInput { get; set; } = string.Empty;
    protected List<TLabel> SearchResults { get; set; } = [];
    protected MudTextField<string>? InputRef;
    protected int InputResetKey;

    protected bool IsAddButtonDisabled => string.IsNullOrWhiteSpace(NewInput);

    protected abstract List<TLabel> SearchAvailableLabels(string? query, IReadOnlySet<int> selectedIds);
    protected abstract TLabel? ResolveOrCreateLabel(string? rawName);

    protected async Task OnInputChanged()
    {
        SearchResults = SearchAvailableLabels(NewInput, SelectedLabelIds);
        await InvokeAsync(StateHasChanged);
    }

    protected async Task OnKeyDown(KeyboardEventArgs e)
    {
        if (e.Key == "Enter" && !string.IsNullOrWhiteSpace(NewInput))
        {
            await AddNew();
        }
        else if (e.Key == "Escape")
        {
            await ResetInputFocus();
        }
    }

    protected async Task AddNew()
    {
        var label = ResolveOrCreateLabel(NewInput);
        if (label == null) return;

        await AddLabel(label);
    }

    protected async Task AddLabel(TLabel label)
    {
        if (!LabelInputUseCase.TryAddLabel(label, SelectedLabels, SelectedLabelIds)) return;

        await OnLabelAdded.InvokeAsync(label);
        await ResetInputFocus();
    }

    protected async Task RemoveLabel(TLabel label)
    {
        LabelInputUseCase.RemoveLabel(label, SelectedLabels, SelectedLabelIds);
        await OnLabelRemoved.InvokeAsync(label);
    }

    protected async Task ResetInputFocus()
    {
        NewInput = string.Empty;
        SearchResults = [];
        await InvokeAsync(StateHasChanged);
        await Task.Yield();
        InputResetKey++;
        await InvokeAsync(StateHasChanged);
        await Task.Yield();
        await Task.Delay(30);
        try
        {
            if (InputRef != null)
            {
                await InputRef.FocusAsync();
            }
        }
        catch
        {
            // игнорируем ошибки фокуса при закрытии диалога или размонтировании
        }
    }
}
