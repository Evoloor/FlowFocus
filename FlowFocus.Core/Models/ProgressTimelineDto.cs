namespace FlowFocus.Core.Models;

/// <summary>
/// Гранулярность временных интервалов на графике прогресса
/// </summary>
public enum ProgressBucketGranularity
{
    Day,
    Week,
    Month,
    Quarter
}

/// <summary>
/// Одна точка (временной интервал) комбинированного графика прогресса и потока задач
/// </summary>
public class ProgressTimelinePointDto
{
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string Label { get; set; } = string.Empty;
    public string TooltipRangeLabel { get; set; } = string.Empty;

    /// <summary>Создано за интервал (все задачи в Scope, включая повторяющиеся)</summary>
    public int CreatedValue { get; set; }

    /// <summary>Создано разовых задач за интервал</summary>
    public int CreatedOneOffValue { get; set; }

    /// <summary>Создано повторяющихся задач за интервал</summary>
    public int CreatedRecurringValue { get; set; }

    /// <summary>Выполнено за интервал (все завершённые задачи в Scope, включая повторяющиеся)</summary>
    public int CompletedValue { get; set; }

    /// <summary>Выполнено разовых задач за интервал</summary>
    public int CompletedOneOffValue { get; set; }

    /// <summary>Выполнено повторяющихся задач за интервал</summary>
    public int CompletedRecurringValue { get; set; }

    /// <summary>Переведено в «Неактуально» за интервал (все задачи в Scope с датой неактуальности)</summary>
    public int IrrelevantValue { get; set; }

    /// <summary>Накопительный % выполненных разовых задач на конец интервала</summary>
    public double? CompletionRatePercentage { get; set; }

    /// <summary>Накопительный вес выполненных разовых задач на конец интервала</summary>
    public int CompletedOneOffWeight { get; set; }

    /// <summary>Накопительный суммарный вес разовых задач (выполненных + активных) на конец интервала</summary>
    public int TotalOneOffWeight { get; set; }

    /// <summary>Объём активного бэклога разовых задач на конец интервала</summary>
    public int ActiveBacklogValue { get; set; }
}

/// <summary>
/// Временной ряд для многослойной диаграммы прогресса и потока задач
/// </summary>
public class ProgressTimelineDto
{
    public ProgressBucketGranularity Granularity { get; set; } = ProgressBucketGranularity.Day;
    public bool ShowProgressLine { get; set; } = true;
    public int MaxFlowValue { get; set; }
    public int MaxBacklogValue { get; set; }
    public double? CurrentCompletionRatePercentage { get; set; }
    public double? CompletionRateDeltaPp { get; set; }
    public int CurrentCompletedOneOffWeight { get; set; }
    public int CurrentTotalOneOffWeight { get; set; }
    public int CurrentActiveBacklogValue { get; set; }
    public int? ActiveBacklogDelta { get; set; }
    public List<ProgressTimelinePointDto> Points { get; set; } = [];
}
