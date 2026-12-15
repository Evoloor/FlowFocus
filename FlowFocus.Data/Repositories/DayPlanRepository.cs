using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Репозиторий состояния плана туду-дня (фиксация дня от авто-добора).
/// </summary>
public class DayPlanRepository(
    StorageContext context,
    INotificationService notificationService)
    : BaseRepository<DayPlanState>(context, notificationService), IDayPlanRepository
{
    protected override DbSet<DayPlanState> GetDbSet() => Context.DayPlanStates;

    public bool IsDayFrozen(TodoDay day)
    {
        var dayDate = day.Date;
        return Context.DayPlanStates
            .AsNoTracking()
            .Any(d => d.TodoDayDate == dayDate && d.IsFrozen);
    }

    public void SetDayFrozen(TodoDay day, bool isFrozen)
    {
        var dayDate = day.Date;
        var existing = Context.DayPlanStates.FirstOrDefault(d => d.TodoDayDate == dayDate);
        if (existing != null)
        {
            if (existing.IsFrozen == isFrozen) return;
            existing.IsFrozen = isFrozen;
            existing.LastChangesOn = DateTime.UtcNow;
            Context.SaveChanges();
            NotifyChanged();
            return;
        }

        if (!isFrozen) return;

        Context.DayPlanStates.Add(new DayPlanState
        {
            Id = GetNextId(),
            TodoDayDate = dayDate,
            IsFrozen = true,
            LastChangesOn = DateTime.UtcNow
        });
        Context.SaveChanges();
        NotifyChanged();
    }
}
