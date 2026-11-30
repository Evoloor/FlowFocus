using System.Globalization;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;
using TaskStatus = FlowFocus.Core.Enums.TaskStatus;

namespace FlowFocus.Core.Services;

/// <summary>
/// Реализация сервиса аналитики и метрик дашборда
/// </summary>
public class DashboardAnalyticsService : IDashboardAnalyticsService
{
    private static DateTime ResolveCurrentDate(DateTime? now) => now?.Date ?? TodoDay.Today.Date;

    private static int GetTaskWeight(TaskItem task, DashboardAggregationMode mode) =>
        mode == DashboardAggregationMode.TimeMinutes ? Math.Max(0, task.EstimatedMinutes ?? 0) : 1;

    private static List<TaskItem> AsTaskList(IEnumerable<TaskItem> tasks) =>
        tasks as List<TaskItem> ?? tasks.ToList();

    /// <inheritdoc />
    public List<TaskItem> GetTasksForDateRange(IEnumerable<TaskItem> allTasks, DateRangeMode mode, DateTime? now = null)
    {
        var tasksList = AsTaskList(allTasks);
        if (mode == DateRangeMode.AllTime || tasksList.Count == 0)
        {
            return tasksList;
        }

        var currentDate = ResolveCurrentDate(now);
        var daysWindow = mode == DateRangeMode.Recent ? 14 : 90;
        var minTargetCount = mode == DateRangeMode.Recent ? 100 : 300;
        var thresholdDate = currentDate.AddDays(-daysWindow);

        // Фильтрация задач за окно дней (по дате завершения, последнего изменения, планирования или создания)
        var windowTasks = tasksList.Where(t =>
            (t.CompletedDate.HasValue && t.CompletedDate.Value.Date >= thresholdDate) ||
            (t.LastChangesOn.Date >= thresholdDate) ||
            (t.ScheduledDate.HasValue && t.ScheduledDate.Value.Date >= thresholdDate) ||
            (t.CreatedDate.Date >= thresholdDate)
        ).ToList();

        // Формула Math.max(window_tasks.Count, limit)
        // Если задач за период меньше целевого минимума, дополняем последними выполненными задачами до целевого лимита
        if (windowTasks.Count < minTargetCount)
        {
            var completedTasks = tasksList
                .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
                .OrderByDescending(t => t.CompletedDate!.Value)
                .Take(minTargetCount)
                .ToList();

            var combined = windowTasks.UnionBy(completedTasks, t => t.Id).ToList();
            return combined;
        }

        return windowTasks;
    }

    /// <inheritdoc />
    public List<TaskItem> ApplyEntityScope(IEnumerable<TaskItem> tasks, DashboardFilter filter)
    {
        var tasksList = AsTaskList(tasks);

        return filter.Scope switch
        {
            EntityScopeType.Active => tasksList
                .Where(t => t.Status != TaskStatus.Completed && t.Status != TaskStatus.Irrelevant)
                .ToList(),

            EntityScopeType.Completed => tasksList
                .Where(t => t.Status == TaskStatus.Completed)
                .ToList(),

            EntityScopeType.Tag => filter.TagFilterMode == TagFilterMode.Untagged
                ? tasksList.Where(t => t.Tags == null || t.Tags.Count == 0).ToList()
                : filter.TagId.HasValue
                    ? tasksList.Where(t => t.Tags != null && t.Tags.Any(tag => tag.TagId == filter.TagId.Value)).ToList()
                    : tasksList,

            EntityScopeType.Condition => filter.ConditionId.HasValue
                ? tasksList.Where(t => t.Conditions != null && t.Conditions.Any(c => c.ConditionId == filter.ConditionId.Value)).ToList()
                : tasksList,

            EntityScopeType.All or _ => tasksList
        };
    }

    /// <inheritdoc />
    public double CalculateActivityMetric(IEnumerable<TaskItem> tasks, DateRangeMode mode, DateTime? now = null)
    {
        var tasksList = AsTaskList(tasks);
        var currentDate = ResolveCurrentDate(now);
        int totalDays;
        DateTime? thresholdDate = null;

        if (mode == DateRangeMode.Recent)
        {
            totalDays = 14;
            thresholdDate = currentDate.AddDays(-14);
        }
        else if (mode == DateRangeMode.Representative)
        {
            totalDays = 90;
            thresholdDate = currentDate.AddDays(-90);
        }
        else // AllTime
        {
            var earliestDate = tasksList
                .Select(t => t.CompletedDate ?? t.CreatedDate)
                .DefaultIfEmpty(currentDate)
                .Min().Date;

            totalDays = Math.Max(1, (currentDate - earliestDate).Days + 1);
        }

        var completedDatesQuery = tasksList
            .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            .Select(t => t.CompletedDate!.Value.Date);

        if (thresholdDate.HasValue)
        {
            completedDatesQuery = completedDatesQuery
                .Where(d => d >= thresholdDate.Value && d <= currentDate);
        }
        else
        {
            completedDatesQuery = completedDatesQuery
                .Where(d => d <= currentDate);
        }

        var completedDates = completedDatesQuery.Distinct().ToHashSet();

        if (completedDates.Count == 0)
        {
            return 0.0;
        }

        var percentage = ((double)completedDates.Count / totalDays) * 100.0;
        return Math.Min(100.0, Math.Round(percentage, 1));
    }

    /// <inheritdoc />
    public int CalculateLongestDependencyChain(IEnumerable<TaskItem> allTasks)
    {
        var tasksList = AsTaskList(allTasks);
        if (tasksList.Count == 0) return 0;

        var adj = BuildDependencyGraph(tasksList);
        if (adj.Count == 0) return 0;

        var maxLength = 0;
        HashSet<int> visitingPath = [];
        Dictionary<int, int> memo = new(adj.Count);

        foreach (var nodeId in adj.Keys)
        {
            var (chainLength, _) = GetMaxDepthDFS(nodeId, adj, visitingPath, memo);
            if (chainLength > maxLength)
            {
                maxLength = chainLength;
            }
        }

        return maxLength;
    }

    /// <inheritdoc />
    public BlockingImpactResult? CalculateMaxTransitiveBlocker(IEnumerable<TaskItem> tasks)
    {
        var activeTasks = tasks.Where(t => t.IsActive).ToList();
        if (activeTasks.Count == 0) return null;

        var activeMap = activeTasks
            .DistinctBy(t => t.Id)
            .ToDictionary(t => t.Id);
        var allowedNodes = activeMap.Keys.ToHashSet();
        var adj = BuildDependencyGraph(activeTasks, allowedNodes);

        TaskItem? bestTask = null;
        var bestCount = 0;

        foreach (var task in activeTasks)
        {
            var blockedCount = CountReachableNodes(task.Id, adj);
            if (blockedCount == 0) continue;

            if (bestTask == null || IsBetterBlockerCandidate(task, blockedCount, bestTask, bestCount))
            {
                bestTask = task;
                bestCount = blockedCount;
            }
        }

        return bestTask != null ? new BlockingImpactResult(bestTask, bestCount) : null;
    }

    private static bool IsBetterBlockerCandidate(TaskItem candidate, int candidateCount, TaskItem currentBest, int currentBestCount)
    {
        if (candidateCount != currentBestCount)
        {
            return candidateCount > currentBestCount;
        }

        var candidatePriority = candidate.Priority?.Order ?? int.MaxValue;
        var currentPriority = currentBest.Priority?.Order ?? int.MaxValue;
        if (candidatePriority != currentPriority)
        {
            return candidatePriority < currentPriority;
        }

        if (candidate.CreatedDate != currentBest.CreatedDate)
        {
            return candidate.CreatedDate < currentBest.CreatedDate;
        }

        return candidate.Id < currentBest.Id;
    }

    private static int CountReachableNodes(int startId, Dictionary<int, HashSet<int>> adj)
    {
        if (!adj.TryGetValue(startId, out var initialNeighbors) || initialNeighbors.Count == 0)
        {
            return 0;
        }

        HashSet<int> visited = [startId];
        Queue<int> queue = new();

        foreach (var neighbor in initialNeighbors)
        {
            if (visited.Add(neighbor))
            {
                queue.Enqueue(neighbor);
            }
        }

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();
            if (!adj.TryGetValue(current, out var nextNeighbors)) continue;

            foreach (var next in nextNeighbors)
            {
                if (visited.Add(next))
                {
                    queue.Enqueue(next);
                }
            }
        }

        return visited.Count - 1;
    }

    private static Dictionary<int, HashSet<int>> BuildDependencyGraph(IEnumerable<TaskItem> tasks, HashSet<int>? allowedNodes = null)
    {
        Dictionary<int, HashSet<int>> adj = new();

        foreach (var task in tasks)
        {
            if (task.Relations != null)
            {
                foreach (var rel in task.Relations)
                {
                    AddRelationEdge(adj, rel, task.Id, allowedNodes);
                }
            }

            if (task.InverseRelations != null)
            {
                foreach (var rel in task.InverseRelations)
                {
                    AddRelationEdge(adj, rel, task.Id, allowedNodes);
                }
            }
        }

        return adj;
    }

    private static void AddRelationEdge(
        Dictionary<int, HashSet<int>> adj,
        TaskRelation rel,
        int currentTaskId,
        HashSet<int>? allowedNodes = null)
    {
        var sourceId = rel.SourceTaskId != 0 ? rel.SourceTaskId : currentTaskId;
        var targetId = rel.TargetTaskId != 0 ? rel.TargetTaskId : currentTaskId;

        if (sourceId == targetId) return;

        int blockerId;
        int blockedId;

        if (rel.Type == RelationType.Blocks)
        {
            blockerId = sourceId;
            blockedId = targetId;
        }
        else if (rel.Type == RelationType.BlockedBy)
        {
            blockerId = targetId;
            blockedId = sourceId;
        }
        else
        {
            return;
        }

        if (allowedNodes != null && (!allowedNodes.Contains(blockerId) || !allowedNodes.Contains(blockedId)))
        {
            return;
        }

        if (!adj.TryGetValue(blockerId, out var set))
        {
            set = [];
            adj[blockerId] = set;
        }
        set.Add(blockedId);
    }

    private static (int Depth, bool HitCycle) GetMaxDepthDFS(
        int nodeId,
        Dictionary<int, HashSet<int>> adj,
        HashSet<int> visitingPath,
        Dictionary<int, int> memo)
    {
        if (visitingPath.Contains(nodeId))
        {
            return (0, true);
        }

        if (memo.TryGetValue(nodeId, out var cachedDepth))
        {
            return (cachedDepth, false);
        }

        visitingPath.Add(nodeId);
        try
        {
            var maxChildDepth = 0;
            var hitCycle = false;

            if (adj.TryGetValue(nodeId, out var neighbors))
            {
                foreach (var neighbor in neighbors)
                {
                    if (visitingPath.Contains(neighbor))
                    {
                        hitCycle = true;
                        continue;
                    }

                    var (childDepth, childHitCycle) = GetMaxDepthDFS(neighbor, adj, visitingPath, memo);
                    if (childHitCycle)
                    {
                        hitCycle = true;
                    }

                    var depth = 1 + childDepth;
                    if (depth > maxChildDepth)
                    {
                        maxChildDepth = depth;
                    }
                }
            }

            if (!hitCycle)
            {
                memo[nodeId] = maxChildDepth;
            }

            return (maxChildDepth, hitCycle);
        }
        finally
        {
            visitingPath.Remove(nodeId);
        }
    }

    /// <inheritdoc />
    public Dictionary<DayOfWeek, double> CalculateWeekdayDistribution(
        IEnumerable<TaskItem> tasks,
        DashboardAggregationMode mode = DashboardAggregationMode.TaskCount)
    {
        Dictionary<DayOfWeek, double> result = new()
        {
            { DayOfWeek.Monday, 0.0 },
            { DayOfWeek.Tuesday, 0.0 },
            { DayOfWeek.Wednesday, 0.0 },
            { DayOfWeek.Thursday, 0.0 },
            { DayOfWeek.Friday, 0.0 },
            { DayOfWeek.Saturday, 0.0 },
            { DayOfWeek.Sunday, 0.0 }
        };

        var completedTasks = tasks
            .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            .Where(t => mode != DashboardAggregationMode.TimeMinutes || t.EstimatedMinutes is > 0)
            .ToList();

        if (completedTasks.Count == 0)
        {
            return result;
        }

        var weightByDate = completedTasks
            .GroupBy(t => t.CompletedDate!.Value.Date)
            .ToDictionary(g => g.Key, g => g.Sum(t => GetTaskWeight(t, mode)));

        var datesByWeekday = weightByDate.Keys.GroupBy(d => d.DayOfWeek);

        foreach (var group in datesByWeekday)
        {
            var weekday = group.Key;
            var activeDates = group.ToList();
            var totalWeightForWeekday = activeDates.Sum(d => weightByDate[d]);
            var activeDaysCount = activeDates.Count;

            if (activeDaysCount > 0)
            {
                result[weekday] = Math.Round((double)totalWeightForWeekday / activeDaysCount, 1);
            }
        }

        return result;
    }

    /// <inheritdoc />
    public PeriodComparisonDto CalculatePeriodComparison(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var isFallbackPulse = filter.DateRange == DateRangeMode.AllTime;
        var periodDays = filter.DateRange == DateRangeMode.Representative ? 90 : 14;
        var today = ResolveCurrentDate(now);
        var currentStart = today.AddDays(-(periodDays - 1));
        var previousStart = today.AddDays(-(2 * periodDays - 1));
        var previousEnd = today.AddDays(-periodDays);

        var scopedTasks = ApplyEntityScope(allTasks, filter);
        var completed = scopedTasks
            .Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            .ToList();

        var currentPeriod = completed
            .Where(t =>
            {
                var d = t.CompletedDate!.Value.Date;
                return d >= currentStart && d <= today;
            })
            .ToList();

        var previousPeriod = completed
            .Where(t =>
            {
                var d = t.CompletedDate!.Value.Date;
                return d >= previousStart && d <= previousEnd;
            })
            .ToList();

        var currentCreated = scopedTasks
            .Where(t =>
            {
                var d = t.CreatedDate.Date;
                return d >= currentStart && d <= today;
            })
            .ToList();

        var previousCreated = scopedTasks
            .Where(t =>
            {
                var d = t.CreatedDate.Date;
                return d >= previousStart && d <= previousEnd;
            })
            .ToList();

        return new PeriodComparisonDto
        {
            PeriodDays = periodDays,
            IsFallbackPulse = isFallbackPulse,
            CompletedTasksCount = new MetricPeriodComparison
            {
                CurrentValue = currentPeriod.Count,
                PreviousValue = previousPeriod.Count
            },
            CompletedTimeMinutes = new MetricPeriodComparison
            {
                CurrentValue = currentPeriod.Sum(t => Math.Max(0, t.EstimatedMinutes ?? 0)),
                PreviousValue = previousPeriod.Sum(t => Math.Max(0, t.EstimatedMinutes ?? 0))
            },
            CreatedTasksCount = new MetricPeriodComparison
            {
                CurrentValue = currentCreated.Count,
                PreviousValue = previousCreated.Count
            },
            CreatedTimeMinutes = new MetricPeriodComparison
            {
                CurrentValue = currentCreated.Sum(t => Math.Max(0, t.EstimatedMinutes ?? 0)),
                PreviousValue = previousCreated.Sum(t => Math.Max(0, t.EstimatedMinutes ?? 0))
            }
        };
    }

    /// <inheritdoc />
    public DashboardDataSlices PrepareDataSlices(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var allList = AsTaskList(allTasks);

        // 1. Фильтрация по временному диапазону
        var dateFiltered = GetTasksForDateRange(allList, filter.DateRange, now);

        // 2. Фильтрация по области сущностей (Scope)
        var fullyFiltered = ApplyEntityScope(dateFiltered, filter);

        // 3. Фильтрация созданных задач с учетом Scope
        List<TaskItem>? createdInScope = null;
        if (filter.DateRange != DateRangeMode.AllTime)
        {
            var currentDate = ResolveCurrentDate(now);
            var daysWindow = filter.DateRange == DateRangeMode.Recent ? 14 : 90;
            var thresholdDate = currentDate.AddDays(-daysWindow);
            createdInScope = fullyFiltered.Where(t => t.CreatedDate.Date >= thresholdDate).ToList();
        }

        return new DashboardDataSlices(allList, dateFiltered, fullyFiltered, createdInScope);
    }

    /// <inheritdoc />
    public DashboardMetricsDto CalculateMetrics(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var slices = PrepareDataSlices(allTasks, filter, now);
        var mode = filter.AggregationMode;

        DashboardMetricsDto dto = new()
        {
            AggregationMode = mode,
            CreatedTasksCount = slices.CreatedInScope?.Count,
            CreatedTasksTimeMinutes = slices.CreatedInScope?.Sum(t => Math.Max(0, t.EstimatedMinutes ?? 0)),
            PeriodComparison = CalculatePeriodComparison(slices.All, filter, now),
            ProgressTimeline = CalculateProgressTimeline(slices.All, filter, now)
        };

        if (slices.FullyFiltered.Count == 0)
        {
            foreach (DayOfWeek dow in Enum.GetValues(typeof(DayOfWeek)))
            {
                dto.WeekdayAverages[dow] = 0.0;
            }
            return dto;
        }

        // === Summary Grid & Deep Analytics Single-Pass Aggregation ===
        dto.ActivityPercentage = CalculateActivityMetric(slices.FullyFiltered, filter.DateRange, now);

        var totalTasksCount = slices.FullyFiltered.Count;
        var totalSubtasksCount = 0;
        var tasksWithTimeEstimateCount = 0;
        var completedWeight = 0;
        var totalCompletionWeight = 0;
        var untaggedCount = 0;
        var untaggedValue = 0;
        var totalFilteredWeight = 0;
        var filteredTotalTimeMinutes = 0;

        long timeSum = 0;
        var timeCount = 0;
        var minTime = int.MaxValue;
        var maxTime = int.MinValue;

        long compSum = 0;
        var compCount = 0;
        var minComp = int.MaxValue;
        var maxComp = int.MinValue;

        long intSum = 0;
        var intCount = 0;
        var minInt = int.MaxValue;
        var maxInt = int.MinValue;

        long priorityOrderSum = 0;
        var priorityCount = 0;
        PriorityLevel? maxPriority = null;
        PriorityLevel? minPriority = null;
        Dictionary<int, PriorityLevel>? distinctPriorities = null;

        foreach (var t in slices.FullyFiltered)
        {
            var weight = GetTaskWeight(t, mode);
            totalFilteredWeight += weight;

            if (t.Subtasks != null)
            {
                totalSubtasksCount += t.Subtasks.Count;
            }

            if (t.EstimatedMinutes is > 0)
            {
                tasksWithTimeEstimateCount++;
            }

            if (!t.IsRecurring && (t.Status == TaskStatus.Completed || t.Status.IsActive()))
            {
                totalCompletionWeight += weight;
                if (t.Status == TaskStatus.Completed)
                {
                    completedWeight += weight;
                }
            }

            if (t.Tags == null || t.Tags.Count == 0)
            {
                untaggedCount++;
                untaggedValue += weight;
            }

            if (t.EstimatedMinutes.HasValue)
            {
                var mins = t.EstimatedMinutes.Value;
                filteredTotalTimeMinutes += mins;
                timeSum += mins;
                timeCount++;
                if (mins < minTime) minTime = mins;
                if (mins > maxTime) maxTime = mins;
            }

            if (t.Complexity.HasValue)
            {
                var comp = t.Complexity.Value;
                compSum += comp;
                compCount++;
                if (comp < minComp) minComp = comp;
                if (comp > maxComp) maxComp = comp;
            }

            if (t.Interest.HasValue)
            {
                var interest = t.Interest.Value;
                intSum += interest;
                intCount++;
                if (interest < minInt) minInt = interest;
                if (interest > maxInt) maxInt = interest;
            }

            if (t.Priority != null)
            {
                var p = t.Priority;
                priorityOrderSum += p.Order;
                priorityCount++;
                if (maxPriority == null || p.Order < maxPriority.Order) maxPriority = p;
                if (minPriority == null || p.Order > minPriority.Order) minPriority = p;
                distinctPriorities ??= new();
                distinctPriorities.TryAdd(p.Id, p);
            }
        }

        dto.TotalTasksCount = totalTasksCount;
        dto.TotalSubtasksCount = totalSubtasksCount;
        dto.TasksWithTimeEstimateCount = tasksWithTimeEstimateCount;
        dto.CompletionRatePercentage = totalCompletionWeight > 0
            ? Math.Round(((double)completedWeight / totalCompletionWeight) * 100.0, 1)
            : 0.0;

        // === Task Structure & Types ===
        dto.StatusDistribution = DistributionHelper.CalculateEnumDistribution<TaskItem, TaskStatus, StatusDistribution>(
            slices.FullyFiltered,
            t => t.Status,
            t => GetTaskWeight(t, mode));
        dto.DateSourceDistribution = DistributionHelper.CalculateEnumDistribution<TaskItem, DateSource, DateSourceDistribution>(
            slices.FullyFiltered,
            t => t.DateSource,
            t => GetTaskWeight(t, mode));
        dto.TagsDistribution = DistributionHelper.CalculateCollectionDistribution(
            slices.FullyFiltered,
            t => t.Tags?.Where(tt => tt.Tag != null).Select(tt => tt.Tag!.Name),
            t => GetTaskWeight(t, mode));
        dto.ConditionsDistribution = DistributionHelper.CalculateCollectionDistribution(
            slices.FullyFiltered,
            t => t.Conditions?.Where(tc => tc.Condition != null).Select(tc => tc.Condition!.Name),
            t => GetTaskWeight(t, mode));

        dto.UntaggedTasksCount = untaggedCount;
        dto.UntaggedTasksValue = untaggedValue;
        dto.UntaggedTasksPercentage = totalFilteredWeight > 0
            ? Math.Round(((double)untaggedValue / totalFilteredWeight) * 100.0, 1)
            : 0.0;

        // === Deep Analytics Grid ===
        dto.FilteredCount = totalTasksCount;
        dto.FilteredTotalTimeMinutes = filteredTotalTimeMinutes;

        if (timeCount > 0)
        {
            dto.FilteredAvgTimeMinutes = Math.Round((double)timeSum / timeCount, 1);
            dto.FilteredMinTimeMinutes = minTime;
            dto.FilteredMaxTimeMinutes = maxTime;
        }

        if (compCount > 0)
        {
            dto.FilteredAvgComplexity = Math.Round((double)compSum / compCount, 1);
            dto.FilteredMinComplexity = minComp;
            dto.FilteredMaxComplexity = maxComp;
        }

        if (intCount > 0)
        {
            dto.FilteredAvgInterest = Math.Round((double)intSum / intCount, 1);
            dto.FilteredMinInterest = minInt;
            dto.FilteredMaxInterest = maxInt;
        }

        if (priorityCount > 0 && distinctPriorities != null)
        {
            dto.FilteredMaxPriority = maxPriority?.Name;
            dto.FilteredMinPriority = minPriority?.Name;

            var avgOrder = (double)priorityOrderSum / priorityCount;
            var avgPriority = distinctPriorities.Values.MinBy(p => Math.Abs(p.Order - avgOrder));
            dto.FilteredAvgPriority = avgPriority?.Name;
        }

        // === Weekday Distribution ===
        dto.WeekdayAverages = CalculateWeekdayDistribution(slices.FullyFiltered, mode);

        // === Records & Interest-Priority Analytics ===
        dto.Records = CalculateRecords(slices.FullyFiltered);
        dto.InterestPriorityDistribution = CalculateInterestPriorityDistribution(slices.FullyFiltered);

        // === Metric Histograms ===
        dto.InterestHistogram = CalculateInterestHistogram(slices.FullyFiltered, mode);
        dto.ComplexityHistogram = CalculateComplexityHistogram(slices.FullyFiltered, mode);
        dto.PriorityHistogram = CalculatePriorityHistogram(slices.FullyFiltered, mode);
        dto.TimeHistogram = CalculateTimeHistogram(slices.FullyFiltered, mode);
        dto.PriorityInterestHistogram = CalculatePriorityInterestHistogram(slices.FullyFiltered);

        return dto;
    }

    private List<DashboardRecordItem> CalculateRecords(List<TaskItem> tasks)
    {
        List<DashboardRecordItem> rawRecords = [];
        var completed = tasks.Where(t => t.Status == TaskStatus.Completed && t.CompletedDate.HasValue).ToList();
        var byDate = completed.GroupBy(t => t.CompletedDate!.Value.Date).ToList();

        // 1. Больше всего завершённых задач за день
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

        // 2. Больше всего сумма времени в завершённых за день дел
        if (byDate.Count > 0 && byDate.Any(g => g.Sum(t => t.EstimatedMinutes ?? 0) > 0))
        {
            var maxTimeGroup = byDate.OrderByDescending(g => g.Sum(t => t.EstimatedMinutes ?? 0)).First();
            var totalMins = maxTimeGroup.Sum(t => t.EstimatedMinutes ?? 0);
            rawRecords.Add(new()
            {
                Title = "Макс. сумма времени за день",
                Value = DurationFormatHelper.FormatMinutes(totalMins),
                Date = maxTimeGroup.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. сумма времени за день", Value = "-", Date = null });
        }

        // Дни с >= 3 завершенными задачами и имеющие оценки интересности
        var eligibleInterestGroups = byDate
            .Where(g => g.Count() >= 3 && g.Any(t => t.Interest.HasValue))
            .ToList();

        // 3. Самая низкая интересность выполненных за день (>= 3 задач)
        if (eligibleInterestGroups.Count > 0)
        {
            var minInterestGroup = eligibleInterestGroups
                .OrderBy(g => g.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value))
                .First();
            var avgInt = minInterestGroup.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value);

            rawRecords.Add(new()
            {
                Title = "Мин. интересность за день (≥3 задач)",
                Value = avgInt.ToString("F1"),
                Date = minInterestGroup.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Мин. интересность за день (≥3 задач)", Value = "-", Date = null });
        }

        // 4. Максимальная интересность выполненных за день (>= 3 задач)
        if (eligibleInterestGroups.Count > 0)
        {
            var maxInterestGroup = eligibleInterestGroups
                .OrderByDescending(g => g.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value))
                .First();
            var avgInt = maxInterestGroup.Where(t => t.Interest.HasValue).Average(t => t.Interest!.Value);

            rawRecords.Add(new()
            {
                Title = "Макс. интересность за день (≥3 задач)",
                Value = avgInt.ToString("F1"),
                Date = maxInterestGroup.Key
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. интересность за день (≥3 задач)", Value = "-", Date = null });
        }

        // 5. Макс сложность выполненной задачи
        var maxCompTask = completed.Where(t => t.Complexity.HasValue).OrderByDescending(t => t.Complexity!.Value).FirstOrDefault();
        if (maxCompTask != null)
        {
            rawRecords.Add(new()
            {
                Title = "Макс. сложность выполненной задачи",
                Value = $"{maxCompTask.Complexity} ({maxCompTask.Title})",
                Date = maxCompTask.CompletedDate?.Date
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. сложность выполненной задачи", Value = "-", Date = null });
        }

        // 6. Макс продолжительность выполненной задачи
        var maxDurTask = completed.Where(t => t.EstimatedMinutes.HasValue).OrderByDescending(t => t.EstimatedMinutes!.Value).FirstOrDefault();
        if (maxDurTask != null)
        {
            rawRecords.Add(new()
            {
                Title = "Макс. продолжительность задачи",
                Value = $"{DurationFormatHelper.FormatMinutes(maxDurTask.EstimatedMinutes!.Value)} ({maxDurTask.Title})",
                Date = maxDurTask.CompletedDate?.Date
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Макс. продолжительность задачи", Value = "-", Date = null });
        }

        // 7. Самая длинная цепочка блокировок
        var chainLength = CalculateLongestDependencyChain(tasks);
        if (chainLength > 1)
        {
            rawRecords.Add(new()
            {
                Title = "Самая длинная цепочка блокировок",
                Value = $"{chainLength} связей",
                Date = null
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Самая длинная цепочка блокировок", Value = "-", Date = null });
        }

        // 8. Задача, блокирующая больше всего активных задач по цепочке
        var maxBlocker = CalculateMaxTransitiveBlocker(tasks);
        if (maxBlocker != null)
        {
            rawRecords.Add(new()
            {
                Title = "Блокирует больше всего задач",
                Value = $"{maxBlocker.BlockedTasksCount} задач ({maxBlocker.BlockerTask.Title})",
                Date = null
            });
        }
        else
        {
            rawRecords.Add(new() { Title = "Блокирует больше всего задач", Value = "-", Date = null });
        }

        // Сортировка по убыванию даты (если дата null, идут в конец)
        var sortedRecords = rawRecords
            .OrderByDescending(r => r.Date ?? DateTime.MinValue)
            .ToList();

        return sortedRecords;
    }

    private static Dictionary<int, double> CalculateInterestPriorityDistribution(List<TaskItem> tasks)
    {
        Span<long> sums = stackalloc long[11];
        Span<int> counts = stackalloc int[11];

        foreach (var t in tasks)
        {
            if (t.Interest is >= 1 and <= 10 && (t.Priority != null || t.PriorityId.HasValue))
            {
                var idx = t.Interest.Value;
                sums[idx] += t.Priority?.Order ?? t.PriorityId ?? 0;
                counts[idx]++;
            }
        }

        Dictionary<int, double> result = new(10);
        for (var interest = 1; interest <= 10; interest++)
        {
            result[interest] = counts[interest] > 0
                ? Math.Round((double)sums[interest] / counts[interest], 1)
                : 0.0;
        }

        return result;
    }

    private static Dictionary<string, int> CalculateInterestHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        var interestTasks = tasks.Where(t => t.Interest.HasValue).ToList();
        if (interestTasks.Count == 0) return new();

        return interestTasks
            .GroupBy(t => t.Interest!.Value)
            .OrderBy(g => g.Key)
            .Select(g => (Key: g.Key.ToString(), Sum: g.Sum(t => GetTaskWeight(t, mode))))
            .Where(x => x.Sum > 0)
            .ToDictionary(x => x.Key, x => x.Sum);
    }

    private static Dictionary<string, int> CalculateComplexityHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        var compTasks = tasks
            .Where(t => t.Complexity.HasValue && GetTaskWeight(t, mode) > 0)
            .ToList();
        if (compTasks.Count == 0) return new();

        var values = compTasks.Select(t => t.Complexity!.Value).OrderBy(v => v).ToList();
        var distinctValues = values.Distinct().ToList();

        // Если уникальных значений мало (<= 8), группируем по точным значениям
        if (distinctValues.Count <= 8)
        {
            return compTasks
                .GroupBy(t => t.Complexity!.Value)
                .OrderBy(g => g.Key)
                .ToDictionary(g => g.Key.ToString(), g => g.Sum(t => GetTaskWeight(t, mode)));
        }

        // Иначе динамически группируем по диапазонным бакетам на основе min и max имеющихся БД-значений
        var minVal = values.Min();
        var maxVal = values.Max();
        var binCount = 5;
        var step = Math.Max(1, (int)Math.Ceiling((double)(maxVal - minVal + 1) / binCount));

        Dictionary<string, int> result = new();
        for (var i = 0; i < binCount; i++)
        {
            var start = minVal + i * step;
            var end = i == binCount - 1 ? maxVal : Math.Min(maxVal, start + step - 1);
            if (start > maxVal) break;

            var label = start == end ? $"{start}" : $"{start}–{end}";
            var sum = compTasks
                .Where(t => t.Complexity!.Value >= start && t.Complexity!.Value <= end)
                .Sum(t => GetTaskWeight(t, mode));
            if (sum > 0 || result.Count > 0)
            {
                result[label] = sum;
            }

            if (end >= maxVal) break;
        }

        return result;
    }

    private static Dictionary<string, int> CalculatePriorityHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        var priorityTasks = tasks
            .Where(t => t.Priority != null || t.PriorityId.HasValue)
            .ToList();

        if (priorityTasks.Count == 0) return new();

        return priorityTasks
            .GroupBy(t => t.Priority?.Name ?? "Не указан")
            .OrderBy(g => g.First().Priority?.Order ?? int.MaxValue)
            .Select(g => (Key: g.Key, Sum: g.Sum(t => GetTaskWeight(t, mode))))
            .Where(x => x.Sum > 0)
            .ToDictionary(x => x.Key, x => x.Sum);
    }

    private static Dictionary<string, int> CalculateTimeHistogram(List<TaskItem> tasks, DashboardAggregationMode mode)
    {
        ReadOnlySpan<string> labels = ["≤15 мин", "16–30 мин", "31–60 мин", "1–2 ч", "2–4 ч", "4–8 ч", ">8 ч"];
        Span<int> totals = stackalloc int[7];
        var anyTime = false;

        foreach (var t in tasks)
        {
            if (!t.EstimatedMinutes.HasValue) continue;
            anyTime = true;

            var m = t.EstimatedMinutes.Value;
            var bucket = m switch
            {
                <= 15 => 0,
                <= 30 => 1,
                <= 60 => 2,
                <= 120 => 3,
                <= 240 => 4,
                <= 480 => 5,
                _ => 6
            };
            totals[bucket] += GetTaskWeight(t, mode);
        }

        if (!anyTime) return new();

        Dictionary<string, int> result = new();
        for (var i = 0; i < labels.Length; i++)
        {
            if (totals[i] > 0)
            {
                result[labels[i]] = totals[i];
            }
        }

        return result;
    }

    public static List<PriorityInterestItemDto> CalculatePriorityInterestHistogram(List<TaskItem> tasks)
    {
        var priorityTasks = tasks
            .Where(t => (t.Priority != null || t.PriorityId.HasValue) && t.Interest.HasValue)
            .ToList();

        if (priorityTasks.Count == 0) return [];

        var grouped = priorityTasks
            .GroupBy(t => t.Priority?.Name ?? "Не указан")
            .Select(g =>
            {
                var firstPriority = g.First().Priority;
                var order = firstPriority?.Order ?? int.MaxValue;
                var color = !string.IsNullOrWhiteSpace(firstPriority?.Color) ? firstPriority.Color : "#808080";
                var avgInterest = Math.Round(g.Average(t => (double)t.Interest!.Value), 1);
                return new PriorityInterestItemDto
                {
                    PriorityName = g.Key,
                    PriorityOrder = order,
                    Color = color,
                    AverageInterest = avgInterest,
                    TaskCount = g.Count()
                };
            })
            .OrderBy(item => item.PriorityOrder)
            .ToList();

        return grouped;
    }

    /// <inheritdoc />
    public ProgressTimelineDto CalculateProgressTimeline(IEnumerable<TaskItem> allTasks, DashboardFilter filter, DateTime? now = null)
    {
        var scopedTasks = ApplyEntityScope(allTasks, filter);
        var showProgressLine = filter.Scope != EntityScopeType.Active && filter.Scope != EntityScopeType.Completed;

        if (scopedTasks.Count == 0)
        {
            return new ProgressTimelineDto
            {
                ShowProgressLine = showProgressLine
            };
        }

        var today = ResolveCurrentDate(now);
        var mode = filter.AggregationMode;
        var (granularity, buckets) = BuildTimelineBuckets(scopedTasks, filter.DateRange, today);

        Dictionary<DateTime, int> createdFlowByDate = new();
        Dictionary<DateTime, int> completedFlowByDate = new();
        Dictionary<DateTime, int> oneOffCreatedByDate = new();
        Dictionary<DateTime, int> oneOffCompletedByDate = new();

        foreach (var t in scopedTasks)
        {
            var weight = GetTaskWeight(t, mode);
            if (weight == 0) continue;

            var createdDate = t.CreatedDate.Date;
            createdFlowByDate[createdDate] = createdFlowByDate.GetValueOrDefault(createdDate) + weight;

            if (t.Status == TaskStatus.Completed && t.CompletedDate.HasValue)
            {
                var completedDate = t.CompletedDate.Value.Date;
                completedFlowByDate[completedDate] = completedFlowByDate.GetValueOrDefault(completedDate) + weight;
            }

            if (!t.IsRecurring && (t.Status == TaskStatus.Completed || t.Status.IsActive()))
            {
                var effectiveCompletedDate = t.Status == TaskStatus.Completed
                    ? (t.CompletedDate?.Date ?? createdDate)
                    : (DateTime?)null;
                var effectiveCreatedDate = effectiveCompletedDate.HasValue && effectiveCompletedDate.Value < createdDate
                    ? effectiveCompletedDate.Value
                    : createdDate;

                oneOffCreatedByDate[effectiveCreatedDate] = oneOffCreatedByDate.GetValueOrDefault(effectiveCreatedDate) + weight;
                if (effectiveCompletedDate.HasValue)
                {
                    oneOffCompletedByDate[effectiveCompletedDate.Value] =
                        oneOffCompletedByDate.GetValueOrDefault(effectiveCompletedDate.Value) + weight;
                }
            }
        }

        var createdArr = ToSortedDateWeights(createdFlowByDate);
        var completedArr = ToSortedDateWeights(completedFlowByDate);
        var oneOffCreatedArr = ToSortedDateWeights(oneOffCreatedByDate);
        var oneOffCompletedArr = ToSortedDateWeights(oneOffCompletedByDate);

        var createdIdx = 0;
        var completedIdx = 0;
        var oneOffCreatedIdx = 0;
        var oneOffCompletedIdx = 0;
        var runningOneOffTotal = 0;
        var runningOneOffCompleted = 0;

        if (buckets.Count > 0)
        {
            var windowStart = buckets[0].Start;
            while (createdIdx < createdArr.Length && createdArr[createdIdx].Date < windowStart)
                createdIdx++;
            while (completedIdx < completedArr.Length && completedArr[completedIdx].Date < windowStart)
                completedIdx++;

            var baselineDate = windowStart.AddDays(-1);
            while (oneOffCreatedIdx < oneOffCreatedArr.Length && oneOffCreatedArr[oneOffCreatedIdx].Date <= baselineDate)
            {
                runningOneOffTotal += oneOffCreatedArr[oneOffCreatedIdx].Weight;
                oneOffCreatedIdx++;
            }
            while (oneOffCompletedIdx < oneOffCompletedArr.Length && oneOffCompletedArr[oneOffCompletedIdx].Date <= baselineDate)
            {
                runningOneOffCompleted += oneOffCompletedArr[oneOffCompletedIdx].Weight;
                oneOffCompletedIdx++;
            }
        }

        var baselineTotal = runningOneOffTotal;
        var baselineCompleted = runningOneOffCompleted;

        List<ProgressTimelinePointDto> points = new(buckets.Count);
        var maxFlow = 0;
        var maxBacklog = 0;

        foreach (var (start, end, label, tooltipLabel) in buckets)
        {
            var createdValue = 0;
            while (createdIdx < createdArr.Length && createdArr[createdIdx].Date <= end)
            {
                if (createdArr[createdIdx].Date >= start)
                    createdValue += createdArr[createdIdx].Weight;
                createdIdx++;
            }

            var completedValue = 0;
            while (completedIdx < completedArr.Length && completedArr[completedIdx].Date <= end)
            {
                if (completedArr[completedIdx].Date >= start)
                    completedValue += completedArr[completedIdx].Weight;
                completedIdx++;
            }

            while (oneOffCreatedIdx < oneOffCreatedArr.Length && oneOffCreatedArr[oneOffCreatedIdx].Date <= end)
            {
                runningOneOffTotal += oneOffCreatedArr[oneOffCreatedIdx].Weight;
                oneOffCreatedIdx++;
            }

            while (oneOffCompletedIdx < oneOffCompletedArr.Length && oneOffCompletedArr[oneOffCompletedIdx].Date <= end)
            {
                runningOneOffCompleted += oneOffCompletedArr[oneOffCompletedIdx].Weight;
                oneOffCompletedIdx++;
            }

            var totalOneOffWeight = runningOneOffTotal;
            var completedOneOffWeight = runningOneOffCompleted;
            var activeBacklog = Math.Max(0, totalOneOffWeight - completedOneOffWeight);
            double? completionRate = totalOneOffWeight > 0
                ? Math.Round((double)completedOneOffWeight / totalOneOffWeight * 100.0, 1)
                : null;

            maxFlow = Math.Max(maxFlow, Math.Max(createdValue, completedValue));
            maxBacklog = Math.Max(maxBacklog, activeBacklog);

            points.Add(new ProgressTimelinePointDto
            {
                StartDate = start,
                EndDate = end,
                Label = label,
                TooltipRangeLabel = tooltipLabel,
                CreatedValue = createdValue,
                CompletedValue = completedValue,
                CompletionRatePercentage = completionRate,
                CompletedOneOffWeight = completedOneOffWeight,
                TotalOneOffWeight = totalOneOffWeight,
                ActiveBacklogValue = activeBacklog
            });
        }

        double? currentCompletionRate = null;
        int currentCompletedOneOff = 0;
        int currentTotalOneOff = 0;
        int currentBacklog = 0;
        double? completionRateDeltaPp = null;
        int? activeBacklogDelta = null;

        if (points.Count > 0)
        {
            var lastPoint = points[^1];
            currentCompletionRate = lastPoint.CompletionRatePercentage;
            currentCompletedOneOff = lastPoint.CompletedOneOffWeight;
            currentTotalOneOff = lastPoint.TotalOneOffWeight;
            currentBacklog = lastPoint.ActiveBacklogValue;

            if (filter.DateRange != DateRangeMode.AllTime)
            {
                var baselineBacklog = Math.Max(0, baselineTotal - baselineCompleted);
                double? baselineRate = baselineTotal > 0
                    ? Math.Round((double)baselineCompleted / baselineTotal * 100.0, 1)
                    : null;

                if (currentCompletionRate.HasValue && baselineRate.HasValue)
                {
                    completionRateDeltaPp = Math.Round(currentCompletionRate.Value - baselineRate.Value, 1);
                }

                if (currentTotalOneOff > 0 || baselineTotal > 0)
                {
                    activeBacklogDelta = currentBacklog - baselineBacklog;
                }
            }
        }

        return new ProgressTimelineDto
        {
            Granularity = granularity,
            ShowProgressLine = showProgressLine,
            MaxFlowValue = maxFlow,
            MaxBacklogValue = maxBacklog,
            CurrentCompletionRatePercentage = currentCompletionRate,
            CompletionRateDeltaPp = completionRateDeltaPp,
            CurrentCompletedOneOffWeight = currentCompletedOneOff,
            CurrentTotalOneOffWeight = currentTotalOneOff,
            CurrentActiveBacklogValue = currentBacklog,
            ActiveBacklogDelta = activeBacklogDelta,
            Points = points
        };
    }

    private static (DateTime Date, int Weight)[] ToSortedDateWeights(Dictionary<DateTime, int> dict)
    {
        if (dict.Count == 0) return [];
        var arr = new (DateTime Date, int Weight)[dict.Count];
        var i = 0;
        foreach (var kv in dict)
        {
            arr[i++] = (kv.Key, kv.Value);
        }
        Array.Sort(arr, static (a, b) => a.Date.CompareTo(b.Date));
        return arr;
    }

    private static (ProgressBucketGranularity Granularity, List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> Buckets)
        BuildTimelineBuckets(List<TaskItem> scopedTasks, DateRangeMode dateRange, DateTime today)
    {
        if (dateRange == DateRangeMode.Recent)
        {
            return (ProgressBucketGranularity.Day, BuildDailyBuckets(today.AddDays(-13), today));
        }

        if (dateRange == DateRangeMode.Representative)
        {
            return (ProgressBucketGranularity.Week, BuildWeeklyBuckets(today.AddDays(-89), today));
        }

        var earliestDate = scopedTasks
            .Select(t =>
            {
                var created = t.CreatedDate.Date;
                return t.Status == TaskStatus.Completed && t.CompletedDate.HasValue && t.CompletedDate.Value.Date < created
                    ? t.CompletedDate.Value.Date
                    : created;
            })
            .DefaultIfEmpty(today)
            .Min();

        if (earliestDate > today)
        {
            earliestDate = today;
        }

        var totalDays = (today - earliestDate).Days + 1;

        if (totalDays <= 21)
        {
            return (ProgressBucketGranularity.Day, BuildDailyBuckets(earliestDate, today));
        }

        if (totalDays <= 140)
        {
            return (ProgressBucketGranularity.Week, BuildWeeklyBuckets(earliestDate, today));
        }

        if (totalDays <= 730)
        {
            return (ProgressBucketGranularity.Month, BuildMonthlyBuckets(earliestDate, today));
        }

        return (ProgressBucketGranularity.Quarter, BuildQuarterlyBuckets(earliestDate, today));
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildDailyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        for (var d = start.Date; d <= end.Date; d = d.AddDays(1))
        {
            buckets.Add((
                d,
                d,
                d.ToString("dd.MM", CultureInfo.InvariantCulture),
                d.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)));
        }
        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildWeeklyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var offsetFromMonday = ((int)current.DayOfWeek + 6) % 7;
            var weekSunday = current.AddDays(6 - offsetFromMonday);
            var bucketEnd = weekSunday < limit ? weekSunday : limit;

            var label = current.ToString("dd.MM", CultureInfo.InvariantCulture);
            var tooltip = current == bucketEnd
                ? current.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)
                : $"{current.ToString("dd.MM", CultureInfo.InvariantCulture)} – {bucketEnd.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)}";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildMonthlyBuckets(DateTime start, DateTime end)
    {
        var ru = CultureInfo.GetCultureInfo("ru-RU");
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var monthEnd = new DateTime(current.Year, current.Month, DateTime.DaysInMonth(current.Year, current.Month));
            var bucketEnd = monthEnd < limit ? monthEnd : limit;

            var shortMonth = ru.DateTimeFormat.GetAbbreviatedMonthName(current.Month).TrimEnd('.');
            var label = $"{shortMonth} {current.ToString("yy", CultureInfo.InvariantCulture)}";

            var fullMonth = ru.DateTimeFormat.GetMonthName(current.Month);
            if (!string.IsNullOrEmpty(fullMonth))
            {
                fullMonth = char.ToUpper(fullMonth[0], ru) + fullMonth[1..];
            }
            var tooltip = $"{fullMonth} {current.Year}";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }

    private static List<(DateTime Start, DateTime End, string Label, string TooltipLabel)> BuildQuarterlyBuckets(DateTime start, DateTime end)
    {
        List<(DateTime, DateTime, string, string)> buckets = [];
        var current = start.Date;
        var limit = end.Date;

        while (current <= limit)
        {
            var quarter = ((current.Month - 1) / 3) + 1;
            var quarterLastMonth = quarter * 3;
            var quarterEnd = new DateTime(current.Year, quarterLastMonth, DateTime.DaysInMonth(current.Year, quarterLastMonth));
            var bucketEnd = quarterEnd < limit ? quarterEnd : limit;

            var label = $"Q{quarter} {current.ToString("yy", CultureInfo.InvariantCulture)}";
            var tooltip = $"Q{quarter} {current.Year} ({current.ToString("dd.MM", CultureInfo.InvariantCulture)} – {bucketEnd.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture)})";

            buckets.Add((current, bucketEnd, label, tooltip));
            current = bucketEnd.AddDays(1);
        }

        return buckets;
    }
}
