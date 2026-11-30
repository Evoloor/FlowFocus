using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace FlowFocus.Data;

/// <summary>
/// Регистрирует Unicode-совместимые функции (lower, upper) в SQLite-соединениях,
/// обеспечивая корректный case-insensitive поиск по кириллице и другим Unicode-алфавитам прямо на уровне SQL.
/// </summary>
public sealed class SqliteFunctionInterceptor : DbConnectionInterceptor
{
    public static readonly SqliteFunctionInterceptor Instance = new();

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        RegisterFunctions(connection);
        base.ConnectionOpened(connection, eventData);
    }

    public override async Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
    {
        RegisterFunctions(connection);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken);
    }

    public static void RegisterFunctions(DbConnection connection)
    {
        if (connection is SqliteConnection sqliteConnection)
        {
            sqliteConnection.CreateFunction("lower", (string? s) => s?.ToLowerInvariant());
            sqliteConnection.CreateFunction("upper", (string? s) => s?.ToUpperInvariant());
        }
    }
}
