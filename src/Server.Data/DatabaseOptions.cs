namespace Server.Data;

public sealed class DatabaseOptions
{
    public const string SectionName = "Database";
    public const string SqliteProvider = "Sqlite";
    public const string PostgresProvider = "PostgreSQL";
    public const string DefaultSqliteConnectionString = "Data Source=billing.db";

    public string Provider { get; set; } = SqliteProvider;

    public string? ConnectionString { get; set; }
}
