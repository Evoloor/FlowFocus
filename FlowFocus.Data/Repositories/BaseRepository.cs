using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Repositories;

/// <summary>
/// Базовый репозиторий прямого доступа к БД через EF Core без глобального кеширования в RAM.
/// </summary>
public abstract class BaseRepository<T>(StorageContext context, INotificationService notificationService) : IRepository<T>
    where T : class, IAuditEntity
{
    protected StorageContext Context { get; } = context;
    protected INotificationService NotificationService { get; } = notificationService;

    protected abstract DbSet<T> GetDbSet();

    protected virtual IQueryable<T> GetBaseQuery() =>
        GetDbSet().AsNoTracking().AsQueryable();

    protected virtual IQueryable<T> GetTrackedQuery() =>
        GetDbSet().AsQueryable();

    public virtual List<T> GetAll() => [.. GetBaseQuery()];

    public virtual T? GetById(int id) =>
        id > 0 ? GetBaseQuery().FirstOrDefault(e => e.Id == id) : null;

    protected T? GetTrackedById(int id)
    {
        if (id > 0) return GetTrackedQuery().FirstOrDefault(e => e.Id == id);
        Console.WriteLine($"Warning: Attempting to get entity with invalid ID: {id}");
        return null;
    }

    public virtual void Add(T entity)
    {
        if (entity.Id == 0)
        {
            entity.Id = GetNextId();
        }

        entity.LastChangesOn = DateTime.UtcNow;
        GetDbSet().Add(entity);
        SaveChangesOrClearTracker();
        NotifyChanged();
    }

    protected int GetNextId()
    {
        var maxId = Context.Set<T>()
            .AsNoTracking()
            .Select(e => (int?)e.Id)
            .Max();

        return maxId.HasValue ? maxId.Value + 1 : 1;
    }

    public virtual void Update(T entity)
    {
        try
        {
            if (entity.Id <= 0)
            {
                throw new InvalidOperationException(
                    $"Invalid entity ID: {entity.Id}. Entity must have a valid ID > 0 for update.");
            }

            var trackedEntity = GetTrackedById(entity.Id)
                ?? throw new InvalidOperationException($"Entity with ID {entity.Id} not found");

            Context.Entry(trackedEntity).CurrentValues.SetValues(entity);
            trackedEntity.LastChangesOn = DateTime.UtcNow;

            SaveChangesOrClearTracker();
            NotifyChanged();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Error in Update: {ex.Message}");
            throw;
        }
    }

    protected void UpdatePartial(int id, Action<T> updateAction, bool saveChanges = true)
    {
        var entity = GetTrackedById(id);
        if (entity == null) return;
        updateAction(entity);
        entity.LastChangesOn = DateTime.UtcNow;

        if (saveChanges)
        {
            SaveChangesOrClearTracker();
            NotifyChanged();
        }
    }

    protected void SaveChangesOrClearTracker()
    {
        try
        {
            Context.SaveChanges();
        }
        catch
        {
            Context.ChangeTracker.Clear();
            throw;
        }
    }

    protected void NotifyChanged() => NotificationService?.NotifyTasksChanged();

    public virtual void Delete(int id)
    {
        var entity = GetTrackedQuery().FirstOrDefault(e => e.Id == id);
        if (entity == null) return;
        GetDbSet().Remove(entity);
        SaveChangesOrClearTracker();
        NotifyChanged();
    }

    public void SaveChanges()
    {
        SaveChangesOrClearTracker();
        NotifyChanged();
    }

    public void SaveChangesSilently()
    {
        if (Context.ChangeTracker.HasChanges())
        {
            SaveChangesOrClearTracker();
        }
    }

    public void SaveChangesAndNotify()
    {
        SaveChangesOrClearTracker();
        NotifyChanged();
    }
}
