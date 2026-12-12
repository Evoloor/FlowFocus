using System.Collections.Concurrent;
using FlowFocus.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace FlowFocus.Data.Auth;

public interface IUserAccountService
{
    Task<AppUser> GetOrCreateGoogleUserAsync(
        string googleSubjectId,
        string email,
        string? displayName,
        string? avatarUrl,
        CancellationToken cancellationToken = default);

    Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default);
}

public sealed class UserDatabaseInitializer
{
    private readonly ConcurrentDictionary<string, Lazy<bool>> _initializedPaths = new(StringComparer.OrdinalIgnoreCase);

    public void EnsureInitialized(string dbPath)
    {
        var fullPath = Path.GetFullPath(dbPath);
        _ = _initializedPaths.GetOrAdd(fullPath, path => new Lazy<bool>(() =>
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var options = new DbContextOptionsBuilder<StorageContext>()
                .UseSqlite($"Data Source={path}")
                .Options;

            using var context = new StorageContext(options);
            context.Database.ExecuteSqlRaw("PRAGMA journal_mode=WAL;");
            context.Database.Migrate();
            return true;
        }));

        // Trigger Lazy evaluation if it was added concurrently
        _ = _initializedPaths[fullPath].Value;
    }
}

public sealed class UserAccountService(
    AuthDbContext authDbContext,
    IUserDatabasePathProvider pathProvider,
    UserDatabaseInitializer databaseInitializer) : IUserAccountService
{
    public async Task<AppUser> GetOrCreateGoogleUserAsync(
        string googleSubjectId,
        string email,
        string? displayName,
        string? avatarUrl,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(googleSubjectId);
        ArgumentException.ThrowIfNullOrWhiteSpace(email);

        var now = DateTime.UtcNow;
        var user = await authDbContext.Users
            .FirstOrDefaultAsync(u => u.GoogleSubjectId == googleSubjectId, cancellationToken);

        if (user is null)
        {
            user = new AppUser
            {
                Id = Guid.NewGuid(),
                GoogleSubjectId = googleSubjectId,
                Email = email,
                DisplayName = displayName,
                AvatarUrl = avatarUrl,
                CreatedAtUtc = now,
                LastLoginAtUtc = now
            };

            authDbContext.Users.Add(user);
        }
        else
        {
            user.Email = email;
            user.DisplayName = displayName;
            user.AvatarUrl = avatarUrl;
            user.LastLoginAtUtc = now;
        }

        await authDbContext.SaveChangesAsync(cancellationToken);

        // Инициализируем и мигрируем персональную БД пользователя при входе
        var userDbPath = pathProvider.GetDatabasePath(user.Id);
        databaseInitializer.EnsureInitialized(userDbPath);

        return user;
    }

    public Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken cancellationToken = default) =>
        authDbContext.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, cancellationToken);
}
