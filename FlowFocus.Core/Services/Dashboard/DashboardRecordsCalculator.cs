using System.Globalization;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Services.Dashboard;

/// <summary>
/// Расчёт рекордов пользователя по выполненным задачам и графу зависимостей.
/// </summary>
internal static class DashboardRecordsCalculator
{
    public static (int? Count, DateTime? Date) CalculateMaxCreatedPerDay(List<TaskItem> tasks)
    {
        if (tasks.Count == 0)
        {
            return (null, null);
        }

        var maxCreatedGroup = tasks
            .GroupBy(t => t.CreatedDate.Date)
            .OrderByDescending(g => g.Count())
            .ThenByDescending(g => g.Key)
            .First();

        return (maxCreatedGroup.Count(), maxCreatedGroup.Key);
    }

    public static List<DashboardRecordItem> CalculateRecords(List<TaskItem> tasks)
    {
        List<DashboardRecordItem> rawRecords = [];
        List<TaskItem> completed = [.. tasks.Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)];
        var byDate = completed.GroupBy(t => t.CompletedDate!.Value.Date).ToList();

        if (byDate.Count > 0)
        {
            var maxCountGroup = byDate.OrderByDescending(g => g.Count()).First();
            rawRecords.Add(new()
            {
                Title = "Макс. завершённых задач за день",
                Value = $"{maxCountGroup.Count()} задач",
                Date = maxCountGroup.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. завершённых задач за день", Value = "-", Date = null });
        }

        var (maxCreatedCount, maxCreatedDate) = CalculateMaxCreatedPerDay(tasks);
        rawRecords.Add(maxCreatedCount.HasValue
            ? new()
            {
                Title = "Макс. создано задач за день",
                Value = $"{maxCreatedCount.Value} задач",
                Date = maxCreatedDate
            }
            : new() { Title = "Макс. создано задач за день", Value = "—", Date = null });

        Dictionary<DateTime, int> minutesByDate = [];
        foreach (var task in tasks)
        {
            foreach (var (date, minutes) in DashboardAnalyticsService.GetCompletedTimeEntries(task))
            {
                minutesByDate[date] = minutesByDate.GetValueOrDefault(date) + minutes;
            }
        }

        if (minutesByDate.Count > 0)
        {
            var maxTimeEntry = minutesByDate.OrderByDescending(kv => kv.Value).First();
            rawRecords.Add(new()
            {
                Title = "Макс. сумма времени за день",
                Value = DurationFormatHelper.FormatMinutes(maxTimeEntry.Value),
                Date = maxTimeEntry.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. сумма времени за день", Value = "-", Date = null });
        }

        var eligibleInterestGroups = byDate
            .Where(g => g.Count() >= 3 && g.Any(t => t.Interest.HasValue))
            .ToList();

        if (eligibleInterestGroups.Count > 0)
        {
            var minInterestGroup = eligibleInterestGroups
                .OrderBy(g => g.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value))
                .First();
            var avgInt = minInterestGroup.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value);

            rawRecords.Add(new()
            {
                Title = "Мин. интересность за день (≥3 задач)",
                Value = avgInt.ToString("F1", CultureInfo.InvariantCulture),
                Date = minInterestGroup.Key
            });

            var maxInterestGroup = eligibleInterestGroups
                .OrderByDescending(g => g.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value))
                .First();
            var maxAvgInt = maxInterestGroup.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value);

            rawRecords.Add(new()
            {
                Title = "Макс. интересность за день (≥3 задач)",
                Value = maxAvgInt.ToString("F1", CultureInfo.InvariantCulture),
                Date = maxInterestGroup.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Мин. интересность за день (≥3 задач)", Value = "-", Date = null });
            rawRecords.Add(new() { Title = "Макс. интересность за день (≥3 задач)", Value = "-", Date = null });
        }

        var maxCompTask = completed.Where(t => t.Complexity.HasValue).OrderByDescending(t => t.Complexity!.Value).FirstOrDefault();
        rawRecords.Add(maxCompTask != null
            ? new()
            {
                Title = "Макс. сложность выполненной задачи",
                Value = $"{maxCompTask.Complexity} ({maxCompTask.Title})",
                Date = maxCompTask.CompletedDate?.Date
            }
            : new() { Title = "Макс. сложность выполненной задачи", Value = "-", Date = null });

        var maxDurTask = completed
            .Where(t => t.EffectiveEstimatedMinutes > 0)
            .OrderByDescending(t => t.EffectiveEstimatedMinutes)
            .FirstOrDefault();
        rawRecords.Add(maxDurTask != null
            ? new()
            {
                Title = "Макс. продолжительность задачи",
                Value = $"{DurationFormatHelper.FormatMinutes(maxDurTask.EffectiveEstimatedMinutes)} ({maxDurTask.Title})",
                Date = maxDurTask.CompletedDate?.Date
            }
            : new() { Title = "Макс. продолжительность задачи", Value = "-", Date = null });

        var chainLength = DependencyGraphAnalytics.CalculateLongestDependencyChain(tasks);
        rawRecords.Add(chainLength > 1
            ? new()
            {
                Title = "Самая длинная цепочка блокировок",
                Value = $"{chainLength} связей",
                Date = null
            }
            : new() { Title = "Самая длинная цепочка блокировок", Value = "-", Date = null });

        var maxBlocker = DependencyGraphAnalytics.CalculateMaxTransitiveBlocker(tasks);
        rawRecords.Add(maxBlocker != null
            ? new()
            {
                Title = "Блокирует больше всего задач",
                Value = $"{maxBlocker.BlockedTasksCount} задач ({maxBlocker.BlockerTask.Title})",
                Date = null
            }
            : new() { Title = "Блокирует больше всего задач", Value = "-", Date = null });

        return [.. rawRecords.OrderByDescending(r => r.Date ?? DateTime.MinValue)];
    }
}
