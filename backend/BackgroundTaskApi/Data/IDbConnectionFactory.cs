using System.Data;

namespace BackgroundTaskApi.Data;

/// <summary>
/// Fábrica de conexões ao banco de dados.
/// Registrada como Singleton no DI — cada chamada a CreateConnection() retorna
/// uma NOVA conexão fechada. O chamador é responsável por abrir e descartar.
///
/// Separar a criação de conexão do uso permite:
/// - Injetar a fábrica em serviços Singleton (ex.: BackgroundService) sem problemas de escopo.
/// - Trocar o provider (SQLite → PostgreSQL, etc.) em um único lugar.
/// </summary>
public interface IDbConnectionFactory
{
    /// <summary>Retorna uma nova conexão fechada. Chame Open() antes de usar.</summary>
    IDbConnection CreateConnection();
}
