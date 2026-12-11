using FlowFocus.Core.Enums;

namespace FlowFocus.Presentation.Editor;

/// <summary>
/// Конвертация длительности между минутами и полями ввода (значение + формат) для редакторов задачи и подзадачи.
/// </summary>
public static class EstimatedTimeConverter
{
    public static (int? Value, TimeFormat Format) FromMinutes(int? estimatedMinutes)
    {
        if (estimatedMinutes == null)
        {
            return (null, TimeFormat.Minutes);
        }

        if (estimatedMinutes >= 60 && estimatedMinutes % 60 == 0)
        {
            return (estimatedMinutes / 60, TimeFormat.Hours);
        }

        return (estimatedMinutes, TimeFormat.Minutes);
    }

    public static int? ToMinutes(int? value, TimeFormat format)
    {
        if (value == null)
        {
            return null;
        }

        return format switch
        {
            TimeFormat.Hours => value * 60,
            _ => value
        };
    }
}
