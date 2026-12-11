using FlowFocus.Presentation.UseCases;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Blazor;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddPresentationLayer(this IServiceCollection services)
    {
        services.AddScoped<TaskActionsUseCase>();
        services.AddScoped<QuickAddTaskUseCase>();
        services.AddScoped<ProcrastinationUseCase>();
        services.AddScoped<OverdueTasksUseCase>();
        services.AddScoped<SettingsUseCase>();
        services.AddScoped<PlannerActionsUseCase>();

        return services;
    }
}
