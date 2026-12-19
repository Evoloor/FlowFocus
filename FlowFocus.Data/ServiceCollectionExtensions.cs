using System.Data;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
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
        services.AddScoped<IDayPlanRepository, DayPlanRepository>();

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
        services.AddScoped<IDayPlanRepository, DayPlanRepository>();

        // Сервисы
        services.AddScoped<ITaskRecurrenceService, TaskRecurrenceService>();
        services.AddScoped<IPlannerService, PlannerService>();
        services.AddScoped<ITagSessionService, TagSessionService>();
        services.AddScoped<IDashboardAnalyticsService, DashboardAnalyticsService>();

        return services;
    }

    public static IReadOnlyList<AppliedPriorityEscalation> InitializeDatabase(this IServiceProvider serviceProvider)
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

            ReconcileLegacySnoozeSchemaIfNeeded(context);
        }

        // Автоматическое создание БД и применение миграций
        context.Database.Migrate();

        // Инициализация TodoDay настройкой времени начала дня
        var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
        TodoDay.Configure(settingsRepo.GetUserSettings().DayStartHour);

        // Актуализация отложенных повышений приоритета на текущий Todo-день
        var appliedEscalations = scope.ServiceProvider.GetRequiredService<IPlannerService>().ActualizePriorities();
        serviceProvider.GetService<IAppInitializationService>()?.RecordStartupEscalations(appliedEscalations);
        return appliedEscalations;
    }

    private static void ReconcileLegacySnoozeSchemaIfNeeded(StorageContext context)
    {
        const string targetMigrationId = "20261214214517_AddSnoozeAndDayPlanState";

        var conn = context.Database.GetDbConnection();
        var shouldClose = conn.State != ConnectionState.Open;
        if (shouldClose)
        {
            conn.Open();
        }

        try
        {
            if (!TableExists(conn, "__EFMigrationsHistory") || !TableExists(conn, "Tasks"))
            {
                return;
            }

            using (var checkMig = conn.CreateCommand())
            {
                checkMig.CommandText = "SELECT COUNT(1) FROM \"__EFMigrationsHistory\" WHERE \"MigrationId\" = @id;";
                var p = checkMig.CreateParameter();
                p.ParameterName = "@id";
                p.Value = targetMigrationId;
                checkMig.Parameters.Add(p);

                if (Convert.ToInt32(checkMig.ExecuteScalar(), CultureInfo.InvariantCulture) > 0)
                {
                    return;
                }
            }

            var taskColumns = GetTableColumns(conn, "Tasks");
            if (!taskColumns.Contains("SnoozedUntilDate"))
            {
                return;
            }

            using var tx = conn.BeginTransaction();

            if (!taskColumns.Contains("IsSnoozeActive"))
            {
                ExecuteNonQuery(conn, tx, "ALTER TABLE \"Tasks\" ADD COLUMN \"IsSnoozeActive\" INTEGER NOT NULL DEFAULT 0;");
            }

            ExecuteNonQuery(conn, tx,
                """
                CREATE TABLE IF NOT EXISTS "DayPlanStates" (
                    "Id" INTEGER NOT NULL CONSTRAINT "PK_DayPlanStates" PRIMARY KEY AUTOINCREMENT,
                    "TodoDayDate" TEXT NOT NULL,
                    "IsFrozen" INTEGER NOT NULL,
                    "LastChangesOn" TEXT NOT NULL
                );
                """);

            ExecuteNonQuery(conn, tx,
                "CREATE UNIQUE INDEX IF NOT EXISTS \"IX_DayPlanStates_TodoDayDate\" ON \"DayPlanStates\" (\"TodoDayDate\");");

            using (var insertMig = conn.CreateCommand())
            {
                insertMig.Transaction = tx;
                insertMig.CommandText = "INSERT INTO \"__EFMigrationsHistory\" (\"MigrationId\", \"ProductVersion\") VALUES (@id, '9.0.10');";
                var p = insertMig.CreateParameter();
                p.ParameterName = "@id";
                p.Value = targetMigrationId;
                insertMig.Parameters.Add(p);
                insertMig.ExecuteNonQuery();
            }

            tx.Commit();
        }
        finally
        {
            if (shouldClose && conn.State == ConnectionState.Open)
            {
                conn.Close();
            }
        }
    }

    private static bool TableExists(System.Data.Common.DbConnection conn, string tableName)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = @name;";
        var p = cmd.CreateParameter();
        p.ParameterName = "@name";
        p.Value = tableName;
        cmd.Parameters.Add(p);
        return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) > 0;
    }

    private static HashSet<string> GetTableColumns(System.Data.Common.DbConnection conn, string tableName)
    {
        HashSet<string> columns = new(StringComparer.OrdinalIgnoreCase);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{tableName}\");";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            columns.Add(reader.GetString(1));
        }
        return columns;
    }

    private static void ExecuteNonQuery(System.Data.Common.DbConnection conn, System.Data.Common.DbTransaction tx, string sql)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
