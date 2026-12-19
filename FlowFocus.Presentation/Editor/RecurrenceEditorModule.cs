using FlowFocus.Core;
using FlowFocus.Core.Enums;
using FlowFocus.Core.Helpers;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.Editor;

public enum RecurrenceChoice
{
    EveryN,
    Weekly,
    DayOfYear
}

public sealed record RecurrenceDraftState(
    bool IsRecurring,
    RecurrenceChoice Choice,
    RecurrenceUnit Unit,
    int? Interval,
    int DoyMonth,
    int DoyDay);

/// <summary>
/// Чистая логика редактирования параметров повторяемости задачи.
/// </summary>
public static class RecurrenceEditorModule
{
    public static readonly (string Name, int Value)[] WeekDays =
    [
        ("Пн", 1), ("Вт", 2), ("Ср", 4), ("Чт", 8), ("Пт", 16), ("Сб", 32), ("Вс", 64)
    ];

    public static readonly (int Number, string Name)[] Months =
    [
        (1, "Январь"), (2, "Февраль"), (3, "Март"), (4, "Апрель"),
        (5, "Май"), (6, "Июнь"), (7, "Июль"), (8, "Август"),
        (9, "Сентябрь"), (10, "Октябрь"), (11, "Ноябрь"), (12, "Декабрь")
    ];

    public static int MaxDaysInMonth(int month) =>
        DateTime.DaysInMonth(2024, Math.Clamp(month, 1, 12));

    public static RecurrenceDraftState ReadFromTask(TaskItem task, DateTime? todayOverride = null)
    {
        var today = todayOverride ?? TodoDay.Today.ToDateTime();

        if (task.IsRecurring)
        {
            if (task.RecurrenceType == RecurrenceType.WeekDays)
            {
                return new RecurrenceDraftState(
                    true,
                    RecurrenceChoice.Weekly,
                    task.RecurrenceUnit,
                    null,
                    today.Month,
                    today.Day);
            }

            if (task.RecurrenceType == RecurrenceType.DayOfYear)
            {
                var fallback = task.ScheduledDate ?? today;
                var month = task.RecurrenceMonth is >= 1 and <= 12 ? task.RecurrenceMonth.Value : fallback.Month;
                var maxDay = MaxDaysInMonth(month);
                var day = task.RecurrenceDay is >= 1 and <= 31 ? Math.Min(task.RecurrenceDay.Value, maxDay) : fallback.Day;
                return new RecurrenceDraftState(
                    true,
                    RecurrenceChoice.DayOfYear,
                    task.RecurrenceUnit,
                    null,
                    month,
                    day);
            }
        }

        return new RecurrenceDraftState(
            task.IsRecurring,
            RecurrenceChoice.EveryN,
            task.RecurrenceUnit,
            task.RecurrenceInterval ?? 1,
            today.Month,
            today.Day);
    }

    public static void SetIsRecurring(TaskItem task, bool isRecurring)
    {
        task.IsRecurring = isRecurring;
        if (isRecurring && task.RecurrenceType == RecurrenceType.None)
        {
            task.RecurrenceType = RecurrenceType.EveryN;
            task.RecurrenceUnit = RecurrenceUnit.Days;
            task.RecurrenceInterval = 1;
        }
    }

    public static RecurrenceDraftState ApplyChoice(
        TaskItem task,
        RecurrenceChoice choice,
        RecurrenceUnit unit,
        int? interval,
        int doyMonth,
        int doyDay,
        DateTime? todayOverride = null)
    {
        var today = todayOverride ?? TodoDay.Today.ToDateTime();

        if (choice == RecurrenceChoice.Weekly)
        {
            task.RecurrenceType = RecurrenceType.WeekDays;
            task.RecurrenceInterval = null;
            task.RecurrenceMonth = null;
            task.RecurrenceDay = null;

            if ((task.RecurrenceWeekDays ?? 0) == 0)
            {
                var dow = (task.ScheduledDate ?? today).DayOfWeek;
                task.RecurrenceWeekDays = dow == DayOfWeek.Sunday ? 64 : 1 << ((int)dow - 1);
            }

            return new RecurrenceDraftState(task.IsRecurring, RecurrenceChoice.Weekly, unit, null, doyMonth, doyDay);
        }

        if (choice == RecurrenceChoice.DayOfYear)
        {
            var fallback = task.ScheduledDate ?? today;
            var month = task.RecurrenceMonth is >= 1 and <= 12 ? task.RecurrenceMonth.Value : fallback.Month;
            var maxDay = MaxDaysInMonth(month);
            var day = task.RecurrenceDay is >= 1 and <= 31 ? Math.Min(task.RecurrenceDay.Value, maxDay) : fallback.Day;
            var (normalizedMonth, normalizedDay) = ApplyDayOfYear(task, month, day);
            return new RecurrenceDraftState(task.IsRecurring, RecurrenceChoice.DayOfYear, unit, null, normalizedMonth, normalizedDay);
        }

        var normalizedInterval = ApplyEveryN(task, unit, interval);
        return new RecurrenceDraftState(task.IsRecurring, RecurrenceChoice.EveryN, unit, normalizedInterval, doyMonth, doyDay);
    }

    public static (int Month, int Day) ApplyDayOfYear(TaskItem task, int month, int day)
    {
        var normalizedMonth = Math.Clamp(month, 1, 12);
        var normalizedDay = Math.Clamp(day, 1, MaxDaysInMonth(normalizedMonth));

        task.RecurrenceType = RecurrenceType.DayOfYear;
        task.RecurrenceInterval = null;
        task.RecurrenceWeekDays = null;
        task.RecurrenceMonth = normalizedMonth;
        task.RecurrenceDay = normalizedDay;

        return (normalizedMonth, normalizedDay);
    }

    public static int ApplyEveryN(TaskItem task, RecurrenceUnit unit, int? interval)
    {
        var normalizedInterval = interval is null or <= 0 ? 1 : interval.Value;
        task.RecurrenceType = RecurrenceType.EveryN;
        task.RecurrenceUnit = unit;
        task.RecurrenceInterval = normalizedInterval;
        task.RecurrenceMonth = null;
        task.RecurrenceDay = null;
        return normalizedInterval;
    }

    public static bool IsWeekDaySelected(TaskItem task, int dayValue) =>
        ((task.RecurrenceWeekDays ?? 0) & dayValue) != 0;

    public static bool IsLastSelectedWeekDay(TaskItem task, int dayValue)
    {
        var current = task.RecurrenceWeekDays ?? 0;
        return (current & dayValue) != 0 && (current & ~dayValue) == 0;
    }

    public static bool ToggleWeekDay(TaskItem task, int dayValue, bool selected)
    {
        var current = task.RecurrenceWeekDays ?? 0;
        if (!selected)
        {
            var remaining = current & ~dayValue;
            if (remaining == 0)
            {
                return false;
            }
            task.RecurrenceWeekDays = remaining;
        }
        else
        {
            task.RecurrenceWeekDays = current | dayValue;
        }

        task.RecurrenceType = RecurrenceType.WeekDays;
        return true;
    }

    public static string FormatSummary(
        TaskItem task,
        RecurrenceChoice choice,
        RecurrenceUnit unit,
        int? interval,
        int doyMonth,
        int doyDay) =>
        choice switch
        {
            RecurrenceChoice.Weekly => RecurrenceFormatHelper.FormatWeekDays(task.RecurrenceWeekDays ?? 0),
            RecurrenceChoice.DayOfYear => RecurrenceFormatHelper.FormatDayOfYear(doyMonth, doyDay),
            _ => RecurrenceFormatHelper.FormatEveryN(unit, interval ?? 1)
        };
}
