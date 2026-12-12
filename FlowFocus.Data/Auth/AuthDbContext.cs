using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Auth;

/// <summary>
/// Центральная БД учётных записей пользователей (отделена от персональных БД задач).
/// </summary>
public class AuthDbContext(DbContextOptions<AuthDbContext> options) : DbContext(options)
{
    public DbSet<AppUser> Users { get; set; } = null!;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<AppUser>(entity =>
        {
            entity.HasKey(u => u.Id);
            entity.HasIndex(u => u.GoogleSubjectId).IsUnique();
            entity.HasIndex(u => u.Email);

            entity.Property(u => u.GoogleSubjectId).HasMaxLength(128).IsRequired();
            entity.Property(u => u.Email).HasMaxLength(256).IsRequired();
            entity.Property(u => u.DisplayName).HasMaxLength(200);
            entity.Property(u => u.AvatarUrl).HasMaxLength(512);
        });
    }
}
