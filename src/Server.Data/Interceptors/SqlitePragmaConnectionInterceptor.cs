using System.Data.Common;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Server.Data.Interceptors;

public sealed class SqlitePragmaConnectionInterceptor : DbConnectionInterceptor
{
    private const string ReadWritePragmaSql =
        "PRAGMA journal_mode = WAL; PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";
    private const string ReadOnlyPragmaSql =
        "PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        ArgumentNullException.ThrowIfNull(connection);

        using var command = connection.CreateCommand();
        command.CommandText = GetPragmaSql(connection);
        command.ExecuteNonQuery();
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(connection);

        await using var command = connection.CreateCommand();
        command.CommandText = GetPragmaSql(connection);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string GetPragmaSql(DbConnection connection)
    {
        if (connection is SqliteConnection sqlite && !string.IsNullOrWhiteSpace(sqlite.ConnectionString))
        {
            var builder = new SqliteConnectionStringBuilder(sqlite.ConnectionString);
            if (builder.Mode == SqliteOpenMode.ReadOnly)
            {
                return ReadOnlyPragmaSql;
            }
        }

        return ReadWritePragmaSql;
    }
}
