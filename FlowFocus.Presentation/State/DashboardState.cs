using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.Extensions.DependencyInjection;

namespace FlowFocus.Presentation.State;

/// <summary>
/// Результат сериализации снимка дашборда в JSON.
/// </summary>
public sealed record DashboardJsonExport(string FileName, string Json);

/// <summary>
/// Состояние, загрузка данных и фильтрация аналитического дашборда.
/// </summary>
public sealed class DashboardState : IDisposable
{
    private static readonly JsonSerializerOptions ExportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly IDashboardAnalyticsService _analyticsService;
    private readonly INotificationService _notificationService;
    private readonly object _loadGate = new();

    private List<TaskItem> _allTasks = [];
    private bool _disposed;
    private bool _isLoadingInProgress;
    private bool _reloadPending;

    public DashboardState(
        IServiceScopeFactory scopeFactory,
        IDashboardAnalyticsService analyticsService,
        INotificationService notificationService)
    {
        _scopeFactory = scopeFactory;
        _analyticsService = analyticsService;
        _notificationService = notificationService;
        _notificationService.OnTasksChanged += OnTasksChanged;
    }

    public event Action? StateChanged;

    public DashboardFilter Filter { get; private set; } = new();
    public List<Tag> Tags { get; private set; } = [];
    public Dictionary<int, int> TagTaskCounts { get; private set; } = [];
    public int UntaggedTaskCount { get; private set; }
    public List<ExternalCondition> Conditions { get; private set; } = [];
    public Dictionary<int, int> ConditionTaskCounts { get; private set; } = [];
    public DashboardMetricsDto Metrics { get; private set; } = new();
    public bool IsLoading { get; private set; } = true;

    public async Task LoadAsync()
    {
        lock (_loadGate)
        {
            if (_disposed) return;
            if (_isLoadingInProgress)
            {
                _reloadPending = true;
                return;
            }

            _isLoadingInProgress = true;
        }

        var shouldNotify = false;
        try
        {
            while (true)
            {
                DashboardFilter currentFilter;
                lock (_loadGate)
                {
                    if (_disposed)
                    {
                        _isLoadingInProgress = false;
                        return;
                    }

                    _reloadPending = false;
                    currentFilter = CloneFilter(Filter);
                }

                var loaded = await Task.Run(async () =>
                {
                    using var scope = _scopeFactory.CreateScope();
                    var taskRepo = scope.ServiceProvider.GetRequiredService<ITaskRepository>();
                    var tagRepo = scope.ServiceProvider.GetRequiredService<ITagRepository>();
                    var conditionRepo = scope.ServiceProvider.GetRequiredService<IExternalConditionRepository>();

                    var tasks = await taskRepo.GetAllForDashboardAsync();
                    var tags = tagRepo.GetAll();
                    var conditions = conditionRepo.GetAll();

                    // Подсчёт задач для сортировки в выпадающих списках тегов и условий
                    var tagCounts = tasks
                        .SelectMany(t => t.Tags ?? [])
                        .GroupBy(tt => tt.TagId)
                        .ToDictionary(g => g.Key, g => g.Count());
                    var untaggedCount = tasks.Count(t => t.Tags == null || t.Tags.Count == 0);

                    var conditionCounts = tasks
                        .SelectMany(t => t.Conditions ?? [])
                        .GroupBy(tc => tc.ConditionId)
                        .ToDictionary(g => g.Key, g => g.Count());

                    var metrics = _analyticsService.CalculateMetrics(tasks, currentFilter);
                    return (tasks, tags, tagCounts, untaggedCount, conditions, conditionCounts, metrics);
                });

                var shouldBreak = false;
                lock (_loadGate)
                {
                    if (_disposed)
                    {
                        _isLoadingInProgress = false;
                        return;
                    }

                    _allTasks = loaded.tasks;
                    Tags = loaded.tags;
                    TagTaskCounts = loaded.tagCounts;
                    UntaggedTaskCount = loaded.untaggedCount;
                    Conditions = loaded.conditions;
                    ConditionTaskCounts = loaded.conditionCounts;
                    Metrics = AreFiltersEqual(currentFilter, Filter)
                        ? loaded.metrics
                        : _analyticsService.CalculateMetrics(_allTasks, Filter);
                    IsLoading = false;

                    if (!_reloadPending)
                    {
                        _isLoadingInProgress = false;
                        shouldBreak = true;
                        shouldNotify = true;
                    }
                }

                if (shouldBreak) break;
            }
        }
        catch
        {
            lock (_loadGate)
            {
                _isLoadingInProgress = false;
                if (_disposed) return;
                IsLoading = false;
                shouldNotify = true;
            }
        }

        if (shouldNotify)
        {
            StateChanged?.Invoke();
        }
    }

    public void SetAggregationMode(DashboardAggregationMode mode)
    {
        lock (_loadGate)
        {
            if (_disposed) return;
            var updated = CloneFilter(Filter);
            updated.AggregationMode = mode;
            Filter = updated;
            RecalculateMetrics();
        }
    }

    public void SetDateRange(DateRangeMode mode)
    {
        lock (_loadGate)
        {
            if (_disposed) return;
            var updated = CloneFilter(Filter);
            updated.DateRange = mode;
            Filter = updated;
            RecalculateMetrics();
        }
    }

    public void SetFilter(DashboardFilter updatedFilter)
    {
        lock (_loadGate)
        {
            if (_disposed) return;
            Filter = CloneFilter(updatedFilter);
            RecalculateMetrics();
        }
    }

    public DashboardJsonExport ExportToJson(DateTime? exportedAt = null)
    {
        DashboardFilter filterSnapshot;
        DashboardMetricsDto metricsSnapshot;
        lock (_loadGate)
        {
            filterSnapshot = CloneFilter(Filter);
            metricsSnapshot = Metrics;
        }

        var timestamp = exportedAt ?? DateTime.Now;
        var fileName = $"flowfocus-dashboard-{timestamp.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.json";
        var payload = new
        {
            ExportedAt = timestamp,
            Filters = filterSnapshot,
            Metrics = metricsSnapshot
        };

        var json = JsonSerializer.Serialize(payload, ExportJsonOptions);
        return new DashboardJsonExport(fileName, json);
    }

    private static DashboardFilter CloneFilter(DashboardFilter source) => new()
    {
        DateRange = source.DateRange,
        Scope = source.Scope,
        TagId = source.TagId,
        TagFilterMode = source.TagFilterMode,
        ConditionId = source.ConditionId,
        AggregationMode = source.AggregationMode
    };

    private static bool AreFiltersEqual(DashboardFilter a, DashboardFilter b) =>
        a.DateRange == b.DateRange &&
        a.Scope == b.Scope &&
        a.TagId == b.TagId &&
        a.TagFilterMode == b.TagFilterMode &&
        a.ConditionId == b.ConditionId &&
        a.AggregationMode == b.AggregationMode;

    public void Dispose()
    {
        lock (_loadGate)
        {
            if (_disposed) return;
            _disposed = true;
            _allTasks = [];
            Tags = [];
            TagTaskCounts = [];
            Conditions = [];
            ConditionTaskCounts = [];
            Metrics = new();
        }

        _notificationService.OnTasksChanged -= OnTasksChanged;
        StateChanged = null;
    }

    private void RecalculateMetrics()
    {
        Metrics = _analyticsService.CalculateMetrics(_allTasks, Filter);
    }

    private void OnTasksChanged()
    {
        lock (_loadGate)
        {
            if (_disposed) return;
        }

        _ = LoadAsync();
    }
}
