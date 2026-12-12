namespace FlowFocus.Data.Auth;

/// <summary>
/// Определяет путь к персональной SQLite-БД для конкретного пользователя.
/// </summary>
public interface IUserDatabasePathProvider
{
    string GetDatabasePath(Guid? userId);
    IReadOnlyList<string> GetAllDatabasePaths();
}

public sealed class UserDatabasePathProvider : IUserDatabasePathProvider
{
    private readonly string _usersDirectory;
    private readonly string _fallbackDbPath;

    public UserDatabasePathProvider(string dataDirectory, string fallbackDbName = "flowfocus.db")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDirectory);
        Directory.CreateDirectory(dataDirectory);

        _usersDirectory = Path.Combine(dataDirectory, "users");
        Directory.CreateDirectory(_usersDirectory);

        _fallbackDbPath = Path.Combine(dataDirectory, fallbackDbName);
    }

    public string GetDatabasePath(Guid? userId)
    {
        if (!userId.HasValue)
        {
            return _fallbackDbPath;
        }

        return Path.Combine(_usersDirectory, $"{userId.Value:N}.db");
    }

    public IReadOnlyList<string> GetAllDatabasePaths()
    {
        var paths = new List<string>();
        if (File.Exists(_fallbackDbPath))
        {
            paths.Add(_fallbackDbPath);
        }

        if (Directory.Exists(_usersDirectory))
        {
            paths.AddRange(Directory.EnumerateFiles(_usersDirectory, "*.db"));
        }

        return paths;
    }
}
