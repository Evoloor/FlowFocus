using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data;

public class StorageContext : DbContext
{
    public DbSet<TaskItem> Tasks { get; set; } = null!;
    public DbSet<SubtaskItem> Subtasks { get; set; } = null!;
    public DbSet<PriorityLevel> Priorities { get; set; } = null!;
    public DbSet<Tag> Tags { get; set; } = null!;
    public DbSet<TaskTag> TaskTags { get; set; } = null!;
    public DbSet<ExternalCondition> ExternalConditions { get; set; } = null!;
    public DbSet<TaskCondition> TaskConditions { get; set; } = null!;
    public DbSet<TaskRelation> TaskRelations { get; set; } = null!;
    public DbSet<RecurringRelationRule> RecurringRelationRules { get; set; } = null!;
    public DbSet<PriorityEscalation> PriorityEscalations { get; set; } = null!;
    public DbSet<UserSettings> Settings { get; set; } = null!;
    public DbSet<DayPlanState> DayPlanStates { get; set; } = null!;

    public StorageContext()
    {
    }

    public StorageContext(DbContextOptions<StorageContext> options) : base(options)
    {
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.AddInterceptors(SqliteFunctionInterceptor.Instance);

        if (!optionsBuilder.IsConfigured)
        {
            optionsBuilder.UseSqlite("Data Source=flowfocus.db");
        }
    }

    public override int SaveChanges()
    {
        EnforceInvariants();
        return base.SaveChanges();
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        EnforceInvariants();
        return base.SaveChangesAsync(cancellationToken);
    }

    private void EnforceInvariants()
    {
        foreach (var entry in ChangeTracker.Entries<TaskItem>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                if (entry.Entity.Status != Core.Enums.TaskStatus.Completed)
                {
                    entry.Entity.CompletedDate = null;
                }

                if (entry.Entity.Status != Core.Enums.TaskStatus.Irrelevant)
                {
                    entry.Entity.IrrelevantDate = null;
                }

                if (entry.Entity.IsInactive)
                {
                    entry.Entity.IsSnoozeActive = false;
                }

                if (entry.Entity.RecurrenceType == Core.Enums.RecurrenceType.EveryN && (entry.Entity.RecurrenceInterval == null || entry.Entity.RecurrenceInterval <= 0))
                {
                    entry.Entity.RecurrenceInterval = 1;
                }
            }
        }

        foreach (var entry in ChangeTracker.Entries<SubtaskItem>())
        {
            if (entry.State is EntityState.Added or EntityState.Modified)
            {
                if (entry.Entity.Status != Core.Enums.TaskStatus.Completed)
                {
                    entry.Entity.CompletedDate = null;
                }

                if (entry.Entity.Status != Core.Enums.TaskStatus.Irrelevant)
                {
                    entry.Entity.IsAutoIrrelevant = false;
                }
            }
        }
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // TaskItem
        modelBuilder.Entity<TaskItem>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.HasIndex(e => new { e.Status, e.ScheduledDate });
            entity.HasIndex(e => new { e.Status, e.CompletedDate });
            entity.HasIndex(e => e.CreatedDate);

            entity.Property(e => e.RecurrenceUnit)
                .HasDefaultValue(Core.Enums.RecurrenceUnit.Days);

            entity.HasOne(e => e.Priority)
                .WithMany()
                .HasForeignKey(e => e.PriorityId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasMany(e => e.Subtasks)
                .WithOne(e => e.ParentTask)
                .HasForeignKey(e => e.ParentTaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Tags)
                .WithOne(e => e.Task)
                .HasForeignKey(e => e.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Conditions)
                .WithOne(e => e.Task)
                .HasForeignKey(e => e.TaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Relations)
                .WithOne(e => e.SourceTask)
                .HasForeignKey(e => e.SourceTaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.InverseRelations)
                .WithOne(e => e.TargetTask)
                .HasForeignKey(e => e.TargetTaskId)
                .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.PriorityEscalations)
                .WithOne(e => e.Task)
                .HasForeignKey(e => e.TaskId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // SubtaskItem
        modelBuilder.Entity<SubtaskItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.IsAutoIrrelevant).HasDefaultValue(false);
        });

        // TaskRelation
        modelBuilder.Entity<TaskRelation>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Scope).HasDefaultValue(Core.Enums.RelationScope.InstanceOnly);
            entity.HasIndex(e => e.RecurringRuleId);
        });

        // RecurringRelationRule
        modelBuilder.Entity<RecurringRelationRule>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.SourceSeriesId);
            entity.HasIndex(e => e.TargetSeriesId);

            entity.HasOne(e => e.SourceTask)
                .WithMany()
                .HasForeignKey(e => e.SourceTaskId)
                .OnDelete(DeleteBehavior.SetNull);

            entity.HasOne(e => e.TargetTask)
                .WithMany()
                .HasForeignKey(e => e.TargetTaskId)
                .OnDelete(DeleteBehavior.SetNull);
        });

        // TaskTag
        modelBuilder.Entity<TaskTag>(entity =>
        {
            entity.HasKey(e => e.Id);

            entity.HasOne(e => e.Tag)
                .WithMany()
                .HasForeignKey(e => e.TagId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // TaskCondition
        modelBuilder.Entity<TaskCondition>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RequireActive).HasDefaultValue(true);

            entity.HasOne(e => e.Condition)
                .WithMany()
                .HasForeignKey(e => e.ConditionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // PriorityLevel
        modelBuilder.Entity<PriorityLevel>(entity =>
        {
            entity.HasKey(e => e.Id);
        });

        // Tag
        modelBuilder.Entity<Tag>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Name).IsUnique();
        });

        // ExternalCondition
        modelBuilder.Entity<ExternalCondition>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.Name).IsUnique();
        });

        // PriorityEscalation
        modelBuilder.Entity<PriorityEscalation>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.IsRecurring).HasDefaultValue(false);

            entity.HasOne(e => e.TargetPriority)
                .WithMany()
                .HasForeignKey(e => e.TargetPriorityId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        // UserSettings
        modelBuilder.Entity<UserSettings>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SuppressCompleteWithOpenSubtasksWarning).HasDefaultValue(false);
        });

        // DayPlanState
        modelBuilder.Entity<DayPlanState>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.TodoDayDate).IsUnique();
        });

        // Seed default priorities
        modelBuilder.Entity<PriorityLevel>().HasData(
            new PriorityLevel { Id = 1, Order = 1, Name = "Критический", Color = "#FF4444" },
            new PriorityLevel { Id = 2, Order = 2, Name = "Высокий", Color = "#FF8C00" },
            new PriorityLevel { Id = 3, Order = 3, Name = "Средний", Color = "#FFD700" },
            new PriorityLevel { Id = 4, Order = 4, Name = "Низкий", Color = "#4CAF50" },
            new PriorityLevel { Id = 5, Order = 5, Name = "Фоновый", Color = "#2196F3" }
        );

        // Seed default settings
        modelBuilder.Entity<UserSettings>().HasData(
            new UserSettings
            {
                Id = 1,
                DayStartHour = 5,
                DailyComplexityLimit = 100,
                DailyTimeLimit = 480,
                DailyTaskLimit = 10,
                AutoDistributeEnabled = true,
                IsDarkMode = true,
                HideTaskTitlesDefault = false,
                DefaultPriorityId = 3,
                SuppressCompleteWithOpenSubtasksWarning = false
            }
        );
    }
}