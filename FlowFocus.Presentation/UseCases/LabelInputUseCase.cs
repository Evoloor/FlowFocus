using FlowFocus.Core;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.UseCases;

/// <summary>
/// Чистая логика поиска, фильтрации, дедупликации и подготовки черновиков меток (тегов и внешних условий).
/// </summary>
public sealed class LabelInputUseCase(
    ITagRepository tagRepo,
    IExternalConditionRepository conditionRepo)
{
    public List<Tag> SearchAvailableTags(string? query, IReadOnlySet<int> selectedIds) =>
        SearchAvailable(query, selectedIds, q => tagRepo.SearchByName(q));

    public Tag? ResolveOrDraftTag(string? rawName, IReadOnlyCollection<Tag>? existingSelected = null)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        var name = rawName.Trim();

        var localMatch = existingSelected?.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (localMatch != null) return localMatch;

        return tagRepo.GetByName(name) ?? new Tag
        {
            Id = NextTempId(existingSelected),
            Name = name
        };
    }

    public List<ExternalCondition> SearchAvailableConditions(string? query, IReadOnlySet<int> selectedIds) =>
        SearchAvailable(query, selectedIds, q => conditionRepo.SearchByName(q));

    public ExternalCondition? ResolveOrDraftCondition(string? rawName, IReadOnlyCollection<ExternalCondition>? existingSelected = null)
    {
        if (string.IsNullOrWhiteSpace(rawName)) return null;
        var name = rawName.Trim();

        var localMatch = existingSelected?.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (localMatch != null) return localMatch;

        return conditionRepo.GetByName(name) ?? new ExternalCondition
        {
            Id = NextTempId(existingSelected),
            Name = name,
            IsActive = false
        };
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

    private static int NextTempId<TLabel>(IReadOnlyCollection<TLabel>? existingSelected) where TLabel : TaskLabelBase
    {
        var minId = existingSelected != null && existingSelected.Count > 0
            ? existingSelected.Min(x => x.Id)
            : 0;
        return Math.Min(0, minId) - 1;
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
