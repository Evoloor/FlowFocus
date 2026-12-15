using FlowFocus.Core;
using Microsoft.Extensions.DependencyInjection;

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
    IServiceScopeFactory scopeFactory)
{
    public ShellSettingsSnapshot LoadShellSettings()
    {
        var settings = settingsRepo.GetUserSettings();
        return settings == null
            ? new ShellSettingsSnapshot(false, true)
            : new ShellSettingsSnapshot(settings.IsDarkMode, settings.AutoDistributeEnabled);
    }

    public void SetDarkMode(bool isDarkMode)
    {
        var settings = settingsRepo.GetUserSettings();
        if (settings == null) return;
        settings.IsDarkMode = isDarkMode;
        settingsRepo.UpdateSettings(settings);
    }

    public void SetAutoDistribute(bool enabled)
    {
        var settings = settingsRepo.GetUserSettings();
        if (settings == null) return;
        settings.AutoDistributeEnabled = enabled;
        settingsRepo.UpdateSettings(settings);
    }

    public bool IsTodayFrozen()
    {
        using var scope = scopeFactory.CreateScope();
        var plannerService = scope.ServiceProvider.GetRequiredService<IPlannerService>();
        return plannerService.IsDayFrozen(TodoDay.Today);
    }

    public void SetTodayFrozen(bool isFrozen)
    {
        using var scope = scopeFactory.CreateScope();
        var plannerService = scope.ServiceProvider.GetRequiredService<IPlannerService>();
        var settings = settingsRepo.GetUserSettings();
        plannerService.SetDayFrozen(TodoDay.Today, isFrozen, settings);
    }

    public async Task<RecalculationResult> RecalculateAllAsync(bool autoDistributeEnabled, bool clearDayFreeze = false)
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

            await Task.Run(() =>
            {
                using var scope = scopeFactory.CreateScope();
                var plannerService = scope.ServiceProvider.GetRequiredService<IPlannerService>();
                if (clearDayFreeze)
                {
                    plannerService.RecalculateAll(settings, clearDayFreeze: true);
                }
                else
                {
                    plannerService.RecalculateAll(settings);
                }
            });

            return new RecalculationResult(RecalculationStatus.Success);
        }
        catch (Exception ex)
        {
            return new RecalculationResult(RecalculationStatus.Error, ex.Message);
        }
    }
}
