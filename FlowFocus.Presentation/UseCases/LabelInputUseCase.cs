using FlowFocus.Core;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.UseCases;

/// <summary>
/// Чистая логика поиска, фильтрации, дедупликации и получения/создания меток (тегов и внешних условий).
/// </summary>
public sealed class LabelInputUseCase(
    ITagRepository tagRepo,
    IExternalConditionRepository conditionRepo)
{
    public List<Tag> SearchAvailableTags(string? query, IReadOnlySet<int> selectedIds) =>
        SearchAvailable(query, selectedIds, q => tagRepo.SearchByName(q));

    public Tag? ResolveOrCreateTag(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        var name = rawName.Trim();
        return tagRepo.GetByName(name) ?? tagRepo.GetOrCreate(name);
    }

    public List<ExternalCondition> SearchAvailableConditions(string? query, IReadOnlySet<int> selectedIds) =>
        SearchAvailable(query, selectedIds, q => conditionRepo.SearchByName(q));

    public ExternalCondition? ResolveOrCreateCondition(string? rawName)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        var name = rawName.Trim();
        return conditionRepo.GetByName(name) ?? conditionRepo.GetOrCreate(name);
    }

    public static List<TLabel> FilterAvailable<TLabel>(
        IEnumerable<TLabel>? items,
        IReadOnlySet<int>? selectedIds) where TLabel : TaskLabelBase
    {
        if (items == null) return [];

        return items
            .Where(item => selectedIds == null || !selectedIds.Contains(item.Id))
            .DistinctBy(item => item.Id)
            .ToList();
    }

    public static bool TryAddLabel<TLabel>(
        TLabel? label,
        ICollection<TLabel> selectedLabels,
        ISet<int> selectedLabelIds) where TLabel : TaskLabelBase
    {
        if (label == null || !selectedLabelIds.Add(label.Id)) return false;

        if (selectedLabels.All(x => x.Id != label.Id))
        {
            selectedLabels.Add(label);
        }

        return true;
    }

    public static void RemoveLabel<TLabel>(
        TLabel? label,
        List<TLabel> selectedLabels,
        ISet<int> selectedLabelIds) where TLabel : TaskLabelBase
    {
        if (label == null) return;

        selectedLabels.RemoveAll(x => x.Id == label.Id);
        selectedLabelIds.Remove(label.Id);
    }

    private static List<TLabel> SearchAvailable<TLabel>(
        string? query,
        IReadOnlySet<int> selectedIds,
        Func<string, List<TLabel>?> search) where TLabel : TaskLabelBase
    {
        if (string.IsNullOrWhiteSpace(query)) return [];
        return FilterAvailable(search(query.Trim()), selectedIds);
    }
}
