using FlowFocus.Core;
using FlowFocus.Core.Models;
using FlowFocus.Core.Services;
using FlowFocus.Data;
using FlowFocus.Data.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

namespace FlowFocus.Tests.Auth;

public sealed class UserAccountIsolationTests : IDisposable
{
    private readonly string _tempDir = Path.Combine(
        Path.GetTempPath(),
        "FlowFocus_AuthTests_" + Guid.NewGuid().ToString("N"));

    public UserAccountIsolationTests()
    {
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public async Task GetOrCreateGoogleUserAsync_CreatesNewUserAndPersonalDatabase_ThenUpdatesOnRepeatLogin()
    {
        var pathProvider = new UserDatabasePathProvider(_tempDir);
        var dbInitializer = new UserDatabaseInitializer();
        var authOptions = new DbContextOptionsBuilder<AuthDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_tempDir, "auth.db")}")
            .Options;

        await using var authDb = new AuthDbContext(authOptions);
        await authDb.Database.EnsureCreatedAsync();

        var service = new UserAccountService(authDb, pathProvider, dbInitializer);

        var created = await service.GetOrCreateGoogleUserAsync(
            googleSubjectId: "google-sub-123",
            email: "alice@example.com",
            displayName: "Alice",
            avatarUrl: "https://example.com/a.png");

        created.Id.Should().NotBeEmpty();
        created.GoogleSubjectId.Should().Be("google-sub-123");
        created.Email.Should().Be("alice@example.com");

        var userDbPath = pathProvider.GetDatabasePath(created.Id);
        File.Exists(userDbPath).Should().BeTrue();

        var updated = await service.GetOrCreateGoogleUserAsync(
            googleSubjectId: "google-sub-123",
            email: "alice.new@example.com",
            displayName: "Alice Updated",
            avatarUrl: "https://example.com/a2.png");

        updated.Id.Should().Be(created.Id);
        updated.Email.Should().Be("alice.new@example.com");
        updated.DisplayName.Should().Be("Alice Updated");
        (await authDb.Users.CountAsync()).Should().Be(1);
    }

    [Fact]
    public async Task AddWebDataLayer_IsolatesTasksAndNotificationsBetweenUsers()
    {
        var services = new ServiceCollection();
        var currentUser = new MutableCurrentUserService();
        services.AddSingleton<ICurrentUserService>(currentUser);
        services.AddWebDataLayer(_tempDir);

        await using var provider = services.BuildServiceProvider();
        provider.InitializeWebDatabases();

        Guid userA;
        Guid userB;
        using (var scope = provider.CreateScope())
        {
            var accountService = scope.ServiceProvider.GetRequiredService<IUserAccountService>();
            userA = (await accountService.GetOrCreateGoogleUserAsync("sub-a", "a@example.com", "A", null)).Id;
            userB = (await accountService.GetOrCreateGoogleUserAsync("sub-b", "b@example.com", "B", null)).Id;
        }

        // User A adds a task
        currentUser.SetUser(userA, "a@example.com", "A");
        using (var scopeA = provider.CreateScope())
        {
            var taskRepoA = scopeA.ServiceProvider.GetRequiredService<ITaskRepository>();
            taskRepoA.Add(new TaskItem { Title = "User A secret task" });
            taskRepoA.GetAll().Should().ContainSingle(t => t.Title == "User A secret task");
        }

        // User B should not see User A's task
        currentUser.SetUser(userB, "b@example.com", "B");
        using (var scopeB = provider.CreateScope())
        {
            var taskRepoB = scopeB.ServiceProvider.GetRequiredService<ITaskRepository>();
            taskRepoB.GetAll().Should().BeEmpty();
            taskRepoB.Add(new TaskItem { Title = "User B task" });
        }

        // Fallback (unauthenticated) user should also be isolated
        currentUser.Clear();
        using (var scopeAnon = provider.CreateScope())
        {
            var taskRepoAnon = scopeAnon.ServiceProvider.GetRequiredService<ITaskRepository>();
            taskRepoAnon.GetAll().Should().BeEmpty();
        }

        // NotificationService must be Scoped (distinct per scope, not shared across users)
        using var scope1 = provider.CreateScope();
        using var scope2 = provider.CreateScope();
        var notif1 = scope1.ServiceProvider.GetRequiredService<INotificationService>();
        var notif2 = scope2.ServiceProvider.GetRequiredService<INotificationService>();
        notif1.Should().NotBeSameAs(notif2);
    }

    [Fact]
    public void TodoDay_BeginDayStartHourScope_OverridesOnlyInsideScope()
    {
        var fakeTime = new FakeTimeProvider(new DateTimeOffset(2026, 12, 11, 6, 30, 0, TimeSpan.Zero));
        TodoDay.Configure(5);

        // At 06:30 with dayStartHour = 5, logical day is Dec 11
        TodoDay.GetToday(fakeTime).Date.Should().Be(new DateTime(2026, 12, 11));

        using (TodoDay.BeginDayStartHourScope(8))
        {
            // Inside scope with dayStartHour = 8, 06:30 is still Dec 10
            TodoDay.GetToday(fakeTime).Date.Should().Be(new DateTime(2026, 12, 10));
        }

        // Restored after dispose
        TodoDay.GetToday(fakeTime).Date.Should().Be(new DateTime(2026, 12, 11));
    }

    private sealed class MutableCurrentUserService : ICurrentUserService
    {
        public Guid? UserId { get; private set; }
        public string? Email { get; private set; }
        public string? DisplayName { get; private set; }
        public bool IsAuthenticated => UserId.HasValue;

        public void SetUser(Guid userId, string email, string displayName)
        {
            UserId = userId;
            Email = email;
            DisplayName = displayName;
        }

        public void Clear()
        {
            UserId = null;
            Email = null;
            DisplayName = null;
        }
    }
}
