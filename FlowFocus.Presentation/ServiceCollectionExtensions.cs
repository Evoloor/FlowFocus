using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.State;
using FlowFocus.Presentation.UseCases;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Presentation;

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
        services.AddScoped<LabelInputUseCase>();

        services.AddTransient<TaskEditorState>();
        services.AddTransient<SubtaskEditorState>();
        services.AddTransient<TaskListState>();
        services.AddTransient<DashboardState>();

        return services;
    }
}
