using Dapper;

namespace BackgroundTaskApi.Data;

/// <summary>
/// Inicializa o esquema do banco de dados SQLite na primeira execução.
/// Substitui o EnsureCreated() do Entity Framework Core.
///
/// Usa "CREATE TABLE IF NOT EXISTS" — idempotente e seguro para reinicializações.
/// </summary>
public static class DatabaseInitializer
{
    public static void Initialize(IDbConnectionFactory factory, ILogger logger)
    {
        using var connection = factory.CreateConnection();
        connection.Open();

        connection.Execute("""
            CREATE TABLE IF NOT EXISTS JobExecutions (
                Id          TEXT    NOT NULL PRIMARY KEY,
                Status      INTEGER NOT NULL DEFAULT 0,
                Progress    INTEGER NOT NULL DEFAULT 0,
                StartedAt   TEXT    NOT NULL,
                CompletedAt TEXT    NULL,
                Message     TEXT    NOT NULL DEFAULT ''
            )
            """);

        logger.LogInformation("SQLite inicializado — tabela JobExecutions pronta.");
    }
}
