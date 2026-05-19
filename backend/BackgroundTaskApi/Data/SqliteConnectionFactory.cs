using System.Data;
using Microsoft.Data.Sqlite;

namespace BackgroundTaskApi.Data;

/// <summary>
/// Implementação SQLite da fábrica de conexões.
/// Usa Microsoft.Data.Sqlite (driver oficial Microsoft para SQLite em .NET).
/// </summary>
public class SqliteConnectionFactory(string connectionString) : IDbConnectionFactory
{
    public IDbConnection CreateConnection() => new SqliteConnection(connectionString);
}
