using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Репозиторий приоритетов
/// </summary>
public class PriorityRepository(StorageContext context, INotificationService notificationService) : BaseRepository<PriorityLevel>(context, notificationService), IPriorityRepository
{
    protected override DbSet<PriorityLevel> GetDbSet() => Context.Priorities;

    public override void Add(PriorityLevel entity)
    {
        if (Context.Priorities.Count() >= 20)
        {
            throw new InvalidOperationException("Maximum 20 priorities limit reached");
        }
        base.Add(entity);
    }

    public List<PriorityLevel> GetAllOrdered()
    {
        return GetBaseQuery().OrderBy(p => p.Order).ToList();
    }

    public PriorityLevel? GetHighestPriority()
    {
        return GetBaseQuery().OrderBy(p => p.Order).FirstOrDefault();
    }

    public List<PriorityLevel> GetPrioritiesHigherThan(int priorityId)
    {
        var priority = GetById(priorityId);
        if (priority == null) return GetAllOrdered();

        return GetBaseQuery()
            .Where(p => p.Order < priority.Order)
            .OrderBy(p => p.Order)
            .ToList();
    }

    public void Reorder(List<int> orderedIds)
    {
        var priorities = Context.Priorities.ToList();
        for (var i = 0; i < orderedIds.Count; i++)
        {
            var priority = priorities.FirstOrDefault(p => p.Id == orderedIds[i]);
            if (priority != null)
            {
                priority.Order = i + 1;
                priority.LastChangesOn = DateTime.UtcNow;
            }
        }
        Context.SaveChanges();
        NotifyChanged();
    }
}