using FlowFocus.Core.Models;
using FlowFocus.Presentation.Models;
using FlowFocus.Presentation.UseCases;
using Microsoft.AspNetCore.Components;
using MudBlazor;

namespace FlowFocus.Blazor.Pages;

public partial class Settings
{
    [Inject] public SettingsUseCase SettingsUseCase { get; set; } = null!;
    [Inject] public ISnackbar Snackbar { get; set; } = null!;
    [Inject] public IDialogService DialogService { get; set; } = null!;

    private UserSettings _settings = new();
    private List<PriorityDraft> _priorityItems = [];
    private List<ExternalCondition> _conditions = [];
    private string _newConditionName = string.Empty;
    private int _dailyTimeHours;

    private static readonly string[] ColorPalette =
    [
        "#FF4444", "#FF8C00", "#FFD700", "#4CAF50", "#2196F3",
        "#9C27B0", "#E91E63", "#00BCD4", "#795548", "#607D8B",
        "#FF5722", "#8BC34A", "#03A9F4", "#673AB7", "#F44336",
        "#FFEB3B", "#009688", "#3F51B5", "#CDDC39", "#FF9800"
    ];

    private MudDropContainer<PriorityDraft>? _dropContainer;

    protected override void OnInitialized()
    {
        LoadSettings();
    }

    private void LoadSettings()
    {
        var snapshot = SettingsUseCase.Load();
        _settings = snapshot.Settings;
        _dailyTimeHours = snapshot.DailyTimeHours;
        _priorityItems = snapshot.Priorities;
        _conditions = snapshot.Conditions;
    }

    private void AddCondition()
    {
        var created = SettingsUseCase.AddCondition(_newConditionName);
        if (created == null) return;

        _newConditionName = string.Empty;
        _conditions = SettingsUseCase.GetConditions();
        Snackbar.Add($"Внешнее условие «{created.Name}» добавлено", Severity.Success);
    }

    private void ToggleConditionActive(ExternalCondition condition, bool isActive)
    {
        SettingsUseCase.ToggleConditionActive(condition.Id, isActive);
        _conditions = SettingsUseCase.GetConditions();
        var statusMsg = isActive ? "активировано" : "выключено";
        Snackbar.Add($"Условие «{condition.Name}» {statusMsg}", isActive ? Severity.Success : Severity.Warning);
    }

    private async Task DeleteConditionWithConfirmation(ExternalCondition condition)
    {
        var confirmed = await DialogService.ShowMessageBox(
            "Удаление внешнего условия",
            $"Вы уверены, что хотите удалить условие \"{condition.Name}\"? Привязанные задачи будут разблокированы, если у них нет других блокеров.",
            yesText: "Удалить", cancelText: "Отмена");

        if (confirmed == true)
        {
            SettingsUseCase.DeleteCondition(condition.Id);
            _conditions = SettingsUseCase.GetConditions();
            Snackbar.Add($"Условие «{condition.Name}» удалено", Severity.Info);
        }
    }

    private void OnPriorityDropped(MudItemDropInfo<PriorityDraft> info)
    {
        if (info.Item == null) return;
        SettingsUseCase.ReorderPriorities(_priorityItems, info.Item, info.IndexInZone);
    }

    private void SetPriorityColor(PriorityDraft item, string color)
    {
        item.Color = color;
    }

    private void AddPriority()
    {
        SettingsUseCase.AddPriority(_priorityItems, ColorPalette);
        _dropContainer?.Refresh();
    }

    private void DeletePriority(PriorityDraft item)
    {
        var result = SettingsUseCase.DeletePriority(_settings, _priorityItems, item);
        if (!result.Deleted)
        {
            Snackbar.Add(result.BlockReason ?? "Нельзя удалить приоритет", Severity.Warning);
            return;
        }

        _dropContainer?.Refresh();
    }

    private void OnPrivacyModeChanged(bool value)
    {
        var result = SettingsUseCase.UpdatePrivacyMode(_settings, value);
        if (!result.Success)
        {
            Snackbar.Add($"Ошибка сохранения: {result.ErrorMessage}", Severity.Error);
        }
    }

    private void ResetToDefaults()
    {
        SettingsUseCase.ResetToDefaults(_settings, out _dailyTimeHours);
        Snackbar.Add("Настройки сброшены к значениям по умолчанию", Severity.Info);
    }

    private void SaveSettings()
    {
        var result = SettingsUseCase.Save(_settings, _dailyTimeHours, _priorityItems);
        if (result.Success)
        {
            Snackbar.Add("Настройки сохранены", Severity.Success);
        }
        else
        {
            Snackbar.Add($"Ошибка сохранения: {result.ErrorMessage}", Severity.Error);
        }
    }
}
