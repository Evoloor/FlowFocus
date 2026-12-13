using FlowFocus.Core.Enums;
using FlowFocus.Core.Models;

namespace FlowFocus.Core.Services.Dashboard;

/// <summary>
/// Расчёт графовых метрик зависимостей (самая длинная цепочка и максимальный транзитивный блокер).
/// </summary>
internal static class DependencyGraphAnalytics
{
    public static int CalculateLongestDependencyChain(List<TaskItem> tasks)
    {
        if (tasks.Count == 0) return 0;

        var adj = BuildDependencyGraph(tasks);
        if (adj.Count == 0) return 0;

        var maxLength = 0;
        HashSet<int> visitingPath = [];
        Dictionary<int, int> memo = new(adj.Count);

        foreach (var nodeId in adj.Keys)
        {
            var (chainLength, _) = GetMaxDepthDfs(nodeId, adj, visitingPath, memo);
            if (chainLength > maxLength)
            {
                maxLength = chainLength;
            }
        }

        return maxLength;
    }

    public static BlockingImpactResult? CalculateMaxTransitiveBlocker(IEnumerable<TaskItem> tasks)
    {
        List<TaskItem> activeTasks = [.. tasks.Where(t => t.IsActive)];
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
        Dictionary<int, HashSet<int>> adj = [];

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

    private static (int Depth, bool HitCycle) GetMaxDepthDfs(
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

                    var (childDepth, childHitCycle) = GetMaxDepthDfs(neighbor, adj, visitingPath, memo);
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
}
