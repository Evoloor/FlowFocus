using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using FlowFocus.Core;
using FlowFocus.Core.Services;
using FlowFocus.Data.Auth;
using FlowFocus.Data.Repositories;
using FlowFocus.Data.Services;

namespace FlowFocus.Data;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddDataLayer(this IServiceCollection services)
    {
        // Регистрация DbContext с конфигурацией по умолчанию (StorageContext.OnConfiguring)
        services.AddDbContext<StorageContext>();

        // Сервис уведомлений (singleton для broadcast между компонентами)
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IAppInitializationService, AppInitializationService>();

        // Репозитории
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();
        services.AddScoped<IPriorityRepository, PriorityRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<IExternalConditionRepository, ExternalConditionRepository>();

        // Сервисы
        services.AddScoped<ITaskRecurrenceService, TaskRecurrenceService>();
        services.AddScoped<IPlannerService, PlannerService>();
        services.AddScoped<ITagSessionService, TagSessionService>();
        services.AddScoped<IDashboardAnalyticsService, DashboardAnalyticsService>();

        return services;
    }

    public static IServiceCollection AddDataLayer(this IServiceCollection services, string dbPath)
    {
        services.AddDbContext<StorageContext>(options => options.UseSqlite($"Data Source={dbPath}"));

        // Сервис уведомлений (singleton для broadcast между компонентами)
        services.AddSingleton<INotificationService, NotificationService>();
        services.AddSingleton<IAppInitializationService, AppInitializationService>();

        // Репозитории
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();
        services.AddScoped<IPriorityRepository, PriorityRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<IExternalConditionRepository, ExternalConditionRepository>();

        // Сервисы
        services.AddScoped<ITaskRecurrenceService, TaskRecurrenceService>();
        services.AddScoped<IPlannerService, PlannerService>();
        services.AddScoped<ITagSessionService, TagSessionService>();
        services.AddScoped<IDashboardAnalyticsService, DashboardAnalyticsService>();

        return services;
    }

    public static void InitializeDatabase(this IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<StorageContext>();

        // Включение WAL-режима для файловой SQLite БД
        if (context.Database.IsSqlite())
        {
            var connStr = context.Database.GetConnectionString();
            if (!string.IsNullOrEmpty(connStr) && !connStr.Contains(":memory:", StringComparison.OrdinalIgnoreCase))
            {
                context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
            }
        }

        // Автоматическое создание БД и применение миграций
        context.Database.Migrate();

        // Инициализация TodoDay настройкой времени начала дня
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        TodoDay.Configure(settingsRepo.GetUserSettings().DayStartHour);

        // Актуализация отложенных повышений приоритета на текущий Todo-день
        scope.ServiceProvider.GetRequiredService<IPlannerService>().ActualizePriorities();
    }

    public static IServiceCollection AddWebDataLayer(this IServiceCollection services, string dataDirectory)
    {
        var pathProvider = new UserDatabasePathProvider(dataDirectory);
        var dbInitializer = new UserDatabaseInitializer();
        var authDbPath = Path.Combine(dataDirectory, "auth.db");

        services.AddSingleton<IUserDatabasePathProvider>(pathProvider);
        services.AddSingleton(dbInitializer);

        services.AddDbContext<AuthDbContext>(options =>
            options.UseSqlite($"Data Source={authDbPath}"));

        services.AddScoped<IUserAccountService, UserAccountService>();

        services.AddDbContext<StorageContext>((sp, options) =>
        {
            var currentUser = sp.GetService<ICurrentUserService>();
            var dbPath = pathProvider.GetDatabasePath(currentUser?.UserId);
            dbInitializer.EnsureInitialized(dbPath);
            options.UseSqlite($"Data Source={dbPath}");
        });

        // В веб-режиме уведомления изолированы в рамках пользовательской сессии (Blazor circuit / HTTP scope)
        services.AddScoped<INotificationService, NotificationService>();
        services.AddSingleton<IAppInitializationService, AppInitializationService>();

        // Репозитории
        services.AddScoped<ITaskRepository, TaskRepository>();
        services.AddScoped<ISettingsRepository, SettingsRepository>();
        services.AddScoped<IPriorityRepository, PriorityRepository>();
        services.AddScoped<ITagRepository, TagRepository>();
        services.AddScoped<IExternalConditionRepository, ExternalConditionRepository>();

        // Сервисы
        services.AddScoped<ITaskRecurrenceService, TaskRecurrenceService>();
        services.AddScoped<IPlannerService, PlannerService>();
        services.AddScoped<ITagSessionService, TagSessionService>();
        services.AddScoped<IDashboardAnalyticsService, DashboardAnalyticsService>();

        return services;
    }

    public static void InitializeWebDatabases(this IServiceProvider serviceProvider)
    {
        using var scope = serviceProvider.CreateScope();

        var authDb = scope.ServiceProvider.GetRequiredService<AuthDbContext>();
        authDb.Database.EnsureCreated();
        if (authDb.Database.IsSqlite())
        {
            authDb.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
        }

        // Инициализация fallback-БД (используется до появления UI логина на 2-м этапе)
        var pathProvider = scope.ServiceProvider.GetRequiredService<IUserDatabasePathProvider>();
        var dbInitializer = scope.ServiceProvider.GetRequiredService<UserDatabaseInitializer>();
        dbInitializer.EnsureInitialized(pathProvider.GetDatabasePath(null));

        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        TodoDay.Configure(settingsRepo.GetUserSettings().DayStartHour);
        scope.ServiceProvider.GetRequiredService<IPlannerService>().ActualizePriorities();
    }
}
