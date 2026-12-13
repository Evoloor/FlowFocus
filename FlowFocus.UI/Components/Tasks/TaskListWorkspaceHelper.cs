using FlowFocus.Core.Models;
using FlowFocus.UI.Components.Primitives;

namespace FlowFocus.UI.Components.Tasks;

/// <summary>
/// Чистая логика раскладки карточек по колонкам и расчёта токенов пагинации.
/// </summary>
internal static class TaskListWorkspaceHelper
{
    public static readonly IReadOnlyList<FfSelect<int>.SelectOption> PageSizeOptions =
    [
        new(10, "10"),
        new(25, "25"),
        new(50, "50"),
        new(100, "100")
    ];

    public static (List<TaskItem> Col0, List<TaskItem> Col1) DistributeShortestColumn(IReadOnlyList<TaskItem> tasks)
    {
        List<TaskItem> col0 = [];
        List<TaskItem> col1 = [];
        var w0 = 0;
        var w1 = 0;

        foreach (var t in tasks)
        {
            var weight = EstimateCardWeight(t);
            if (w0 <= w1)
            {
                col0.Add(t);
                w0 += weight;
            }
            else
            {
                col1.Add(t);
                w1 += weight;
            }
        }

        return (col0, col1);
    }

    public static List<int?> BuildPageTokens(int current, int total)
    {
        List<int?> tokens = [];
        if (total <= 7)
        {
            for (var p = 1; p <= total; p++) tokens.Add(p);
            return tokens;
        }

        tokens.Add(1);
        var windowStart = Math.Max(2, current - 1);
        var windowEnd = Math.Min(total - 1, current + 1);

        if (windowStart > 2) tokens.Add(null);
        for (var p = windowStart; p <= windowEnd; p++) tokens.Add(p);
        if (windowEnd < total - 1) tokens.Add(null);
        tokens.Add(total);

        return tokens;
    }

    private static int EstimateCardWeight(TaskItem t)
    {
        var w = 4; // Base card padding + header
        if (t.Title.Length > 48) w += 2;
        if (!string.IsNullOrWhiteSpace(t.Description))
        {
            var descLines = Math.Clamp((int)Math.Ceiling(t.Description.Length / 52.0), 1, 3);
            w += 1 + descLines;
        }

        var escCount = t.PriorityEscalations.Count(e => !e.IsApplied);
        if (escCount > 0) w += 2 + escCount / 2;
        if (t.Conditions.Count > 0) w += 1 + (t.Conditions.Count + 1) / 2;
        if (t.Tags.Count > 0) w += 1 + (t.Tags.Count + 2) / 3;

        var hasMetrics = t.TotalEstimatedMinutes > 0 || t.TotalComplexity > 0 || t.Interest.HasValue;
        var relCount = t.Relations.Count + t.InverseRelations.Count;
        if (hasMetrics || relCount > 0)
        {
            w += 2 + (relCount > 0 ? (relCount + 1) / 2 : 0);
        }

        if (t.Subtasks.Count > 0) w += 3;
        return w;
    }
}
