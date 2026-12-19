using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Presentation;
using FlowFocus.Presentation.Editor;
using FlowFocus.Presentation.UseCases;
using FlowFocus.UI;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Tests;

/// <summary>
/// Smoke-тесты целостности схемы БД, миграции с предыдущих версий, валидации DI-графа и старта приложения.
/// </summary>
[Trait("Category", "Smoke")]
[Collection("StaticState")]
public class AppStartupAndMigrationSmokeTests
{
    [Fact]
    public void StorageContext_ShouldHaveNoPendingModelChanges()
    {
        var options = new DbContextOptionsBuilder<StorageContext>()
            .UseSqlite("DataSource=:memory:")
            .Options;

        using var context = new StorageContext(options);

        context.Database.HasPendingModelChanges().Should().BeFalse(
            "в моделях данных есть изменения без EF Core миграции. " +
            "Выполните 'dotnet ef migrations add <Name> --project FlowFocus.Data --startup-project FlowFocus.WebApp'");
    }

    [Fact]
    public void ApplicationStartup_FullDiValidationAndInitializeDatabase_ExecutesCleanly()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"flowfocus_startup_smoke_{Guid.NewGuid():N}.db");

        try
        {
            var services = new ServiceCollection();
            services.AddDataLayer(tempDbPath);
            services.AddPresentationLayer();
            services.AddFlowFocusUi();

            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            var act = () =>
            {
                serviceProvider.InitializeDatabase();
                serviceProvider.GetRequiredService<IAppInitializationService>().MarkInitialized();
            };

            act.Should().NotThrow("запуск приложения и инициализация БД с полным DI-графом должны проходить без исключений");

            using var scope = serviceProvider.CreateScope();
            var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
            var settingsRepo = scope.ServiceProvider.GetRequiredService<ISettingsRepository>();
            var dayPlanRepo = scope.ServiceProvider.GetRequiredService<IDayPlanRepository>();
            var plannerService = scope.ServiceProvider.GetRequiredService<IPlannerService>();
            _ = scope.ServiceProvider.GetRequiredService<TaskActionsUseCase>();
            _ = scope.ServiceProvider.GetRequiredService<PlannerActionsUseCase>();
            _ = scope.ServiceProvider.GetRequiredService<ProcrastinationUseCase>();
            _ = scope.ServiceProvider.GetRequiredService<OverdueTasksUseCase>();
            _ = scope.ServiceProvider.GetRequiredService<SettingsUseCase>();
            _ = scope.ServiceProvider.GetRequiredService<TaskEditorState>();

            settingsRepo.GetUserSettings().Should().NotBeNull();
            dayPlanRepo.IsDayFrozen(TodoDay.Today).Should().BeFalse();
            plannerService.IsDayFrozen(TodoDay.Today).Should().BeFalse();
            taskRepo.GetTodayTasks().Should().BeEmpty();
            taskRepo.GetOverdueTasks().Should().BeEmpty();
        }
        finally
        {
            CleanupSqliteFiles(tempDbPath);
        }
    }

    [Fact]
    public void ApplicationStartup_MigrationFromPreviousSchema_AppliesCleanly()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"flowfocus_mig_smoke_{Guid.NewGuid():N}.db");

        try
        {
            var options = new DbContextOptionsBuilder<StorageContext>()
                .UseSqlite($"Data Source={tempDbPath}")
                .Options;

            using (var preCtx = new StorageContext(options))
            {
                var migrator = preCtx.Database.GetService<IMigrator>();
                migrator.Migrate("20261208141903_AddRecurringRelationsDoyAndEscalations");

                preCtx.Database.ExecuteSqlRaw(
                    """
                    INSERT INTO Tasks (Id, Title, Status, CreatedDate, LastChangesOn, DateSource, HideUnderSpoiler, IsFavorite, IsRecurring, RecurrenceType, RecurrenceUnit)
                    VALUES (777, 'Задача до миграции', 1, '2026-12-01T10:00:00Z', '2026-12-01T10:00:00Z', 0, 0, 0, 0, 0, 0);
                    """);
            }

            var services = new ServiceCollection();
            services.AddDataLayer(tempDbPath);
            services.AddPresentationLayer();
            services.AddFlowFocusUi();

            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            var act = () => serviceProvider.InitializeDatabase();
            act.Should().NotThrow("миграция существующей БД на новую схему (snooze + day_freeze) должна проходить без ошибок");

            using var scope = serviceProvider.CreateScope();
            var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
            var dayPlanRepo = scope.ServiceProvider.GetRequiredService<IDayPlanRepository>();

            var migratedTask = taskRepo.GetById(777);
            migratedTask.Should().NotBeNull();
            migratedTask!.Title.Should().Be("Задача до миграции");
            migratedTask.IsSnoozeActive.Should().BeFalse();
            migratedTask.SnoozedUntilDate.Should().BeNull();
            migratedTask.Status.Should().Be(TaskStatus.Planned);

            dayPlanRepo.IsDayFrozen(TodoDay.Today).Should().BeFalse();
            dayPlanRepo.SetDayFrozen(TodoDay.Today, true);
            dayPlanRepo.IsDayFrozen(TodoDay.Today).Should().BeTrue();
        }
        finally
        {
            CleanupSqliteFiles(tempDbPath);
        }
    }

    [Fact]
    public void ApplicationStartup_MigrationFromLegacyTaskSnoozingBranchDb_ReconcilesCleanly()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"flowfocus_legacy_snooze_smoke_{Guid.NewGuid():N}.db");

        try
        {
            var options = new DbContextOptionsBuilder<StorageContext>()
                .UseSqlite($"Data Source={tempDbPath}")
                .Options;

            using (var preCtx = new StorageContext(options))
            {
                var migrator = preCtx.Database.GetService<IMigrator>();
                migrator.Migrate("20261208141903_AddRecurringRelationsDoyAndEscalations");

                // Имитируем след миграции 20260930085514_AddSnoozeAndDayLock из ветки TaskSnoozing
                preCtx.Database.ExecuteSqlRaw(
                    """
                    ALTER TABLE "Tasks" ADD COLUMN "SnoozedUntilDate" TEXT NULL;
                    INSERT INTO "__EFMigrationsHistory" ("MigrationId", "ProductVersion")
                    VALUES ('20260930085514_AddSnoozeAndDayLock', '9.0.10');
                    INSERT INTO Tasks (Id, Title, Status, CreatedDate, LastChangesOn, DateSource, HideUnderSpoiler, IsFavorite, IsRecurring, RecurrenceType, RecurrenceUnit, SnoozedUntilDate)
                    VALUES (888, 'Задача со следом TaskSnoozing', 1, '2026-12-01T10:00:00Z', '2026-12-01T10:00:00Z', 0, 0, 0, 0, 0, 0, '2026-12-20T00:00:00');
                    """);
            }

            var services = new ServiceCollection();
            services.AddDataLayer(tempDbPath);
            services.AddPresentationLayer();
            services.AddFlowFocusUi();

            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            var firstRun = () => serviceProvider.InitializeDatabase();
            firstRun.Should().NotThrow("повторная колонка SnoozedUntilDate от ветки TaskSnoozing должна безопасно согласоваться");

            var secondRun = () => serviceProvider.InitializeDatabase();
            secondRun.Should().NotThrow("повторная инициализация должна быть идемпотентной");

            using var scope = serviceProvider.CreateScope();
            var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
            var dayPlanRepo = scope.ServiceProvider.GetRequiredService<IDayPlanRepository>();

            var migratedTask = taskRepo.GetById(888);
            migratedTask.Should().NotBeNull();
            migratedTask!.SnoozedUntilDate.Should().Be(new DateTime(2026, 12, 20));
            migratedTask.IsSnoozeActive.Should().BeFalse();

            dayPlanRepo.SetDayFrozen(TodoDay.Today, true);
            dayPlanRepo.IsDayFrozen(TodoDay.Today).Should().BeTrue();
        }
        finally
        {
            CleanupSqliteFiles(tempDbPath);
        }
    }

    [Fact]
    public async Task ApplicationStartup_BackfillIrrelevantDateMigration_PopulatesLegacyNullIrrelevantDatesOnly()
    {
        var tempDbPath = Path.Combine(Path.GetTempPath(), $"flowfocus_irrel_backfill_{Guid.NewGuid():N}.db");

        try
        {
            var options = new DbContextOptionsBuilder<StorageContext>()
                .UseSqlite($"Data Source={tempDbPath}")
                .Options;

            using (var preCtx = new StorageContext(options))
            {
                var migrator = preCtx.Database.GetService<IMigrator>();
                migrator.Migrate("20261219184500_AddIrrelevantDate");

                preCtx.Database.ExecuteSqlRaw(
                    """
                    INSERT INTO Tasks (Id, Title, Status, CreatedDate, LastChangesOn, IrrelevantDate, DateSource, HideUnderSpoiler, IsFavorite, IsRecurring, RecurrenceType, RecurrenceUnit, IsSnoozeActive)
                    VALUES
                        (901, 'Legacy Irrelevant', 3, '2026-12-01 09:00:00', '2026-12-10 14:35:22.1234567', NULL, 0, 0, 0, 0, 0, 0, 0),
                        (902, 'Existing IrrelevantDate', 3, '2026-12-01 09:00:00', '2026-12-18 10:00:00', '2026-12-15 00:00:00', 0, 0, 0, 0, 0, 0, 0),
                        (903, 'Planned Task', 1, '2026-12-01 09:00:00', '2026-12-10 14:35:22', NULL, 0, 0, 0, 0, 0, 0, 0),
                        (904, 'Legacy Default LastChangesOn', 3, '2026-12-05 11:00:00', '0001-01-01 00:00:00', NULL, 0, 0, 0, 0, 0, 0, 0);
                    """);
            }

            var services = new ServiceCollection();
            services.AddDataLayer(tempDbPath);
            services.AddPresentationLayer();
            services.AddFlowFocusUi();

            using var serviceProvider = services.BuildServiceProvider(new ServiceProviderOptions
            {
                ValidateScopes = true,
                ValidateOnBuild = true
            });

            var firstRun = () => serviceProvider.InitializeDatabase();
            firstRun.Should().NotThrow();

            var secondRun = () => serviceProvider.InitializeDatabase();
            secondRun.Should().NotThrow("повторная инициализация должна быть идемпотентной");

            using var scope = serviceProvider.CreateScope();
            var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();

            taskRepo.GetById(901)!.IrrelevantDate.Should().Be(new DateTime(2026, 12, 10));
            taskRepo.GetById(902)!.IrrelevantDate.Should().Be(new DateTime(2026, 12, 15));
            taskRepo.GetById(903)!.IrrelevantDate.Should().BeNull();
            taskRepo.GetById(904)!.IrrelevantDate.Should().Be(new DateTime(2026, 12, 5));

            var dashboardTasks = await taskRepo.GetAllForDashboardAsync();
            var timeline = new DashboardAnalyticsService().CalculateProgressTimeline(
                dashboardTasks,
                new DashboardFilter { DateRange = DateRangeMode.Recent },
                new DateTime(2026, 12, 19));

            timeline.Points.Single(p => p.StartDate == new DateTime(2026, 12, 10)).IrrelevantValue.Should().Be(1);
            timeline.Points.Single(p => p.StartDate == new DateTime(2026, 12, 15)).IrrelevantValue.Should().Be(1);
        }
        finally
        {
            CleanupSqliteFiles(tempDbPath);
        }
    }

    private static void CleanupSqliteFiles(string dbPath)
    {
        SqliteConnection.ClearAllPools();
        foreach (var path in new[] { dbPath, $"{dbPath}-wal", $"{dbPath}-shm" })
        {
            if (File.Exists(path))
            {
                try { File.Delete(path); } catch { /* ignore */ }
            }
        }
    }
}
