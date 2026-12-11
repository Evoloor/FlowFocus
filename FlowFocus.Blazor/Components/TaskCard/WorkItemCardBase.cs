using FlowFocus.Blazor.Helpers;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Presentation.State;
using Microsoft.AspNetCore.Components;

namespace FlowFocus.Blazor.Components;

/// <summary>
/// Базовый класс для карточек рабочих элементов (TaskCard, SubtaskCard).
/// Инкапсулирует реакцию на настройки приватности, состояние спойлера и единое вычисление CSS-классов.
/// </summary>
public abstract class WorkItemCardBase<T> : ComponentBase, IDisposable where T : WorkItemBase
{
    [Inject] public ShellState ShellState { get; set; } = null!;

    protected UserSettings? _settings;
    protected bool _spoilerRevealed;
    private bool _disposed;

    protected abstract T WorkItem { get; }

    protected override void OnInitialized()
    {
        _settings = ShellState.Settings;
        ShellState.SettingsChanged += OnSettingsChanged;
    }

    protected virtual void OnSettingsChanged()
    {
        if (_disposed) return;
        _settings = ShellState.Settings;
        _ = InvokeAsync(() =>
        {
            if (!_disposed) StateHasChanged();
        });
    }

    protected virtual bool ShouldHideUnderSpoiler =>
        (_settings?.HideTaskTitlesDefault ?? false) && (WorkItem?.HideUnderSpoiler ?? false);

    protected virtual void ToggleSpoiler()
    {
        _spoilerRevealed = !_spoilerRevealed;
    }

    protected virtual string GetCardClass(bool isNested = false, DisplayMode displayMode = DisplayMode.List)
    {
        if (WorkItem == null) return "task-card";
        return WorkItemStyleHelper.GetCardClass(WorkItem, isNested, displayMode);
    }

    protected virtual string GetTitleClass()
    {
        if (WorkItem == null) return string.Empty;
        return WorkItemStyleHelper.GetTitleClass(WorkItem);
    }

    public virtual void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ShellState.SettingsChanged -= OnSettingsChanged;
    }
}
