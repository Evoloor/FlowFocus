using FlowFocus.Core;
using FlowFocus.Core.Models;

namespace FlowFocus.Presentation.Editor;

/// <summary>
/// Состояние тегов и внешних условий в черновике редактора задачи: подсказки, выбор, отложенный учёт использования и сохранение.
/// </summary>
internal sealed class TaskEditorLabelState(
    ITagRepository tagRepo,
    IExternalConditionRepository conditionRepo,
    ITagSessionService tagSessionService)
{
    private readonly List<Tag> _pendingUsedTags = [];
    private readonly List<ExternalCondition> _pendingUsedConditions = [];

    public List<Tag> SuggestedTags { get; private set; } = [];
    public List<Tag> SelectedTags { get; private set; } = [];
    public HashSet<int> SelectedTagIds { get; private set; } = [];
    public List<ExternalCondition> SuggestedConditions { get; private set; } = [];
    public List<ExternalCondition> SelectedConditions { get; private set; } = [];
    public HashSet<int> SelectedConditionIds { get; private set; } = [];
    public Dictionary<int, bool> ConditionRequirements { get; private set; } = [];

    public void Reset()
    {
        _pendingUsedTags.Clear();
        _pendingUsedConditions.Clear();
        SelectedTags = [];
        SelectedTagIds = [];
        SelectedConditions = [];
        SelectedConditionIds = [];
        ConditionRequirements = [];
    }

    public void LoadFromTask(TaskItem source)
    {
        _pendingUsedTags.Clear();
        _pendingUsedConditions.Clear();

        if (source.Tags.Count > 0)
        {
            SelectedTags = [.. source.Tags.Select(tt => tt.Tag).OfType<Tag>()];
            SelectedTagIds = [.. SelectedTags.Select(t => t.Id)];
        }
        else
        {
            SelectedTags = [];
            SelectedTagIds = [];
        }

        if (source.Conditions.Count > 0)
        {
            SelectedConditions = [.. source.Conditions.Select(tc => tc.Condition).OfType<ExternalCondition>()];
            SelectedConditionIds = [.. SelectedConditions.Select(c => c.Id)];
            ConditionRequirements = source.Conditions
                .Where(tc => tc.Condition != null)
                .GroupBy(tc => tc.ConditionId)
                .ToDictionary(g => g.Key, g => g.First().RequireActive);
        }
        else
        {
            SelectedConditions = [];
            SelectedConditionIds = [];
            ConditionRequirements = [];
        }
    }

    public void AddTag(Tag tag)
    {
        if (SelectedTagIds.Add(tag.Id))
        {
            SelectedTags.Add(tag);
        }

        if (_pendingUsedTags.All(t => t.Id != tag.Id))
        {
            _pendingUsedTags.Add(tag);
        }

        RefreshSuggestedTags();
    }

    public void RemoveTag(Tag? tag)
    {
        if (tag == null) return;

        SelectedTags.RemoveAll(t => t.Id == tag.Id);
        SelectedTagIds.Remove(tag.Id);
        _pendingUsedTags.RemoveAll(t => t.Id == tag.Id);
        RefreshSuggestedTags();
    }

    public void AddCondition(ExternalCondition condition)
    {
        if (SelectedConditionIds.Add(condition.Id))
        {
            SelectedConditions.Add(condition);
        }

        ConditionRequirements.TryAdd(condition.Id, true);
        if (_pendingUsedConditions.All(c => c.Id != condition.Id))
        {
            _pendingUsedConditions.Add(condition);
        }

        RefreshSuggestedConditions();
    }

    public void RemoveCondition(ExternalCondition? condition)
    {
        if (condition == null) return;

        SelectedConditions.RemoveAll(c => c.Id == condition.Id);
        SelectedConditionIds.Remove(condition.Id);
        ConditionRequirements.Remove(condition.Id);
        _pendingUsedConditions.RemoveAll(c => c.Id == condition.Id);
        RefreshSuggestedConditions();
    }

    public void SetConditionRequirement(int conditionId, bool requireActive)
    {
        ConditionRequirements[conditionId] = requireActive;
    }

    public void RefreshSuggestedTags()
    {
        var allSuggested = tagSessionService.GetSuggestedTags(10) ?? [];
        SuggestedTags = [.. allSuggested.Where(t => !SelectedTagIds.Contains(t.Id)).Take(5)];

        if (SuggestedTags.Count < 5)
        {
            var popular = tagRepo.GetPopularTags(10) ?? [];
            foreach (var tag in popular.Where(t => !SelectedTagIds.Contains(t.Id) && SuggestedTags.All(s => s.Id != t.Id)))
            {
                if (SuggestedTags.Count >= 5) break;
                SuggestedTags.Add(tag);
            }
        }
    }

    public void RefreshSuggestedConditions()
    {
        var allSuggested = tagSessionService.GetSuggestedConditions(10) ?? [];
        SuggestedConditions = [.. allSuggested.Where(c => !SelectedConditionIds.Contains(c.Id)).Take(5)];

        if (SuggestedConditions.Count < 5)
        {
            var popular = conditionRepo.GetPopularConditions(10) ?? [];
            foreach (var cond in popular.Where(c => !SelectedConditionIds.Contains(c.Id) && SuggestedConditions.All(s => s.Id != c.Id)))
            {
                if (SuggestedConditions.Count >= 5) break;
                SuggestedConditions.Add(cond);
            }
        }
    }

    public void PersistDraftLabelsAndAssignToTask(TaskItem task)
    {
        for (var i = 0; i < SelectedTags.Count; i++)
        {
            var tag = SelectedTags[i];
            if (tag.Id > 0) continue;

            var oldId = tag.Id;
            var persisted = tagRepo.GetOrCreate(tag.Name);
            SelectedTags[i] = persisted;
            SelectedTagIds.Remove(oldId);
            SelectedTagIds.Add(persisted.Id);

            var pendingIdx = _pendingUsedTags.FindIndex(t => t.Id == oldId);
            if (pendingIdx >= 0) _pendingUsedTags[pendingIdx] = persisted;
        }

        for (var i = 0; i < SelectedConditions.Count; i++)
        {
            var cond = SelectedConditions[i];
            if (cond.Id > 0) continue;

            var oldId = cond.Id;
            var persisted = conditionRepo.GetOrCreate(cond.Name);
            SelectedConditions[i] = persisted;
            SelectedConditionIds.Remove(oldId);
            SelectedConditionIds.Add(persisted.Id);

            if (ConditionRequirements.Remove(oldId, out var requireActive))
            {
                ConditionRequirements.TryAdd(persisted.Id, requireActive);
            }

            var pendingIdx = _pendingUsedConditions.FindIndex(c => c.Id == oldId);
            if (pendingIdx >= 0) _pendingUsedConditions[pendingIdx] = persisted;
        }

        task.Tags = [.. SelectedTags
            .DistinctBy(t => t.Id)
            .Select(tag => new TaskTag { TagId = tag.Id })];

        task.Conditions = [.. SelectedConditions
            .DistinctBy(c => c.Id)
            .Select(cond => new TaskCondition
            {
                ConditionId = cond.Id,
                RequireActive = ConditionRequirements.GetValueOrDefault(cond.Id, true)
            })];
    }

    public void FlushPendingUsage()
    {
        foreach (var tag in _pendingUsedTags.Where(t => t.Id > 0 && SelectedTagIds.Contains(t.Id)).DistinctBy(t => t.Id))
        {
            tagSessionService.MarkTagUsed(tag);
        }
        _pendingUsedTags.Clear();

        foreach (var cond in _pendingUsedConditions.Where(c => c.Id > 0 && SelectedConditionIds.Contains(c.Id)).DistinctBy(c => c.Id))
        {
            tagSessionService.MarkConditionUsed(cond);
        }
        _pendingUsedConditions.Clear();
    }
}
