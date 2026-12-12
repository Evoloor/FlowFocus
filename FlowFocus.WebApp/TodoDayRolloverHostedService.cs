using System.Collections.Concurrent;
using FlowFocus.Core;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Data.Auth;
using FlowFocus.Data.Repositories;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.WebApp;

/// <summary>
/// Фоновый сервис, запускающий актуализацию приоритетов при наступлении нового логического дня (<see cref="TodoDay"/>)
/// для каждой персональной БД пользователя.
/// </summary>
public sealed class TodoDayRolloverHostedService(
    IUserDatabasePathProvider pathProvider,
    UserDatabaseInitializer databaseInitializer,
    ILogger<TodoDayRolloverHostedService> logger) : BackgroundService
{
    private readonly ConcurrentDictionary<string, TodoDay> _lastActualizedByDb = new(StringComparer.OrdinalIgnoreCase);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using PeriodicTimer timer = new(TimeSpan.FromMinutes(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            foreach (var dbPath in pathProvider.GetAllDatabasePaths())
            {
                if (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                try
                {
                    databaseInitializer.EnsureInitialized(dbPath);

                    var options = new DbContextOptionsBuilder<StorageContext>()
                        .UseSqlite($"Data Source={dbPath}")
                        .Options;

                    using var context = new StorageContext(options);
                    var dayStartHour = context.Settings.AsNoTracking()
                        .Select(s => (int?)s.DayStartHour)
                        .FirstOrDefault() ?? 5;

                    using var dayScope = TodoDay.BeginDayStartHourScope(dayStartHour);
                    var currentDay = TodoDay.Today;

                    if (_lastActualizedByDb.TryGetValue(dbPath, out var lastDay) && lastDay == currentDay)
                    {
                        continue;
                    }

                    var taskRepo = new TaskRepository(context, new NotificationService());
                    var plannerService = new PlannerService(taskRepo);
                    plannerService.ActualizePriorities();

                    _lastActualizedByDb[dbPath] = currentDay;
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    logger.LogError(ex, "Ошибка при актуализации приоритетов на новый Todo-день для БД {DbPath}", dbPath);
                }
            }
        }
    }
}
