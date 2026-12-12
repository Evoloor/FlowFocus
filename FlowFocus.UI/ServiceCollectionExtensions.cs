using FlowFocus.UI.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.UI;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddFlowFocusUi(this IServiceCollection services)
    {
        services.AddScoped<FfToastService>();
        services.AddScoped<FfWorkspaceCoordinator>();
        return services;
    }
}
