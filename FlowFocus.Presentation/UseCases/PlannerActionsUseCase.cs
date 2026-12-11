using FlowFocus.Core;
using FlowFocus.Core.Services;

namespace FlowFocus.Presentation.UseCases;

public sealed record ShellSettingsSnapshot(bool IsDarkMode, bool AutoDistributeEnabled);

public enum RecalculationStatus
{
    Success,
    SettingsNotFound,
    Error
}

public sealed record RecalculationResult(RecalculationStatus Status, string? Message = null);

/// <summary>
/// Сценарии глобального shell-слоя: тема, авто-распределение и полный пересчёт задач.
/// </summary>
public sealed class PlannerActionsUseCase(
    ISettingsRepository settingsRepo,
    IPlannerService plannerService,
    INotificationService notificationService)
{
    public ShellSettingsSnapshot LoadShellSettings()
    {
        var settings = settingsRepo.GetUserSettings();
        return new ShellSettingsSnapshot(settings.IsDarkMode, settings.AutoDistributeEnabled);
    }

    public void SetDarkMode(bool isDarkMode)
    {
        var settings = settingsRepo.GetUserSettings();
        settings.IsDarkMode = isDarkMode;
        settingsRepo.UpdateSettings(settings);
    }

    public void SetAutoDistribute(bool enabled)
    {
        try
        {
            var settings = settingsRepo.GetUserSettings();
            if (settings == null) return;
            settings.AutoDistributeEnabled = enabled;
            settingsRepo.UpdateSettings(settings);
        }
        catch
        {
        }
    }

    public async Task<RecalculationResult> RecalculateAllAsync(bool autoDistributeEnabled)
    {
        try
        {
            var settings = settingsRepo.GetUserSettings();
            if (settings == null)
            {
                return new RecalculationResult(RecalculationStatus.SettingsNotFound, "Настройки не найдены");
            }

            settings.AutoDistributeEnabled = autoDistributeEnabled;
            settingsRepo.UpdateSettings(settings);

            await Task.Run(() => plannerService.RecalculateAll(settings));

            notificationService.NotifyTasksChanged();
            return new RecalculationResult(RecalculationStatus.Success);
        }
        catch (Exception ex)
        {
            return new RecalculationResult(RecalculationStatus.Error, ex.Message);
        }
    }
}
