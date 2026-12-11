using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.State;

/// <summary>
/// Сортировка и иммутабельные переходы фильтра области сущностей дашборда.
/// </summary>
public static class DashboardFilterHelper
{
    public static List<Tag> SortTags(IEnumerable<Tag> tags, IReadOnlyDictionary<int, int> tagTaskCounts) =>
        tags
            .OrderByDescending(t => tagTaskCounts.GetValueOrDefault(t.Id, 0))
            .ThenBy(t => t.Name)
            .ToList();

    public static List<ExternalCondition> SortConditions(
        IEnumerable<ExternalCondition> conditions,
        IReadOnlyDictionary<int, int> conditionTaskCounts) =>
        conditions
            .OrderByDescending(c => conditionTaskCounts.GetValueOrDefault(c.Id, 0))
            .ThenBy(c => c.Name)
            .ToList();

    public static DashboardFilter WithScope(
        DashboardFilter current,
        EntityScopeType scope,
        IReadOnlyList<Tag> sortedTags,
        IReadOnlyList<ExternalCondition> sortedConditions)
    {
        var next = Clone(current);
        next.Scope = scope;

        if (scope == EntityScopeType.Tag && next.TagFilterMode == TagFilterMode.SpecificTag && !next.TagId.HasValue)
        {
            if (sortedTags.Count > 0)
            {
                next.TagId = sortedTags[0].Id;
            }
            else
            {
                next.TagFilterMode = TagFilterMode.Untagged;
            }
        }
        else if (scope == EntityScopeType.Condition && sortedConditions.Count > 0 && !next.ConditionId.HasValue)
        {
            next.ConditionId = sortedConditions[0].Id;
        }

        return next;
    }

    public static DashboardFilter WithTagSelection(DashboardFilter current, TagFilterSelection selection)
    {
        var next = Clone(current);
        next.TagFilterMode = selection.Mode;
        next.TagId = selection.TagId;
        return next;
    }

    public static DashboardFilter WithCondition(DashboardFilter current, int? conditionId)
    {
        var next = Clone(current);
        next.ConditionId = conditionId;
        return next;
    }

    private static DashboardFilter Clone(DashboardFilter source) => new()
    {
        DateRange = source.DateRange,
        Scope = source.Scope,
        TagId = source.TagId,
        TagFilterMode = source.TagFilterMode,
        ConditionId = source.ConditionId,
        AggregationMode = source.AggregationMode
    };
}
