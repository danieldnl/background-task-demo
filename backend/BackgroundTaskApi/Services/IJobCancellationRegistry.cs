namespace BackgroundTaskApi.Services;

/// <summary>
/// Registro de CancellationTokenSource por job.
/// Permite cancelar um job específico sem afetar outros jobs em execução.
/// Registrado como Singleton — compartilhado entre o endpoint de cancelamento
/// e o JobProcessorService.
/// </summary>
public interface IJobCancellationRegistry
{
    /// <summary>
    /// Registra um job e retorna seu CancellationToken individual.
    /// O token criado é VINCULADO ao linkedToken (stoppingToken do host),
    /// portanto é cancelado tanto pelo usuário quanto pelo shutdown da aplicação.
    /// </summary>
    CancellationToken Register(Guid jobId, CancellationToken linkedToken);

    /// <summary>
    /// Cancela um job específico.
    /// Retorna true se o job estava registrado (em execução).
    /// Retorna false se o job ainda não estava registrado (ainda pendente na fila).
    /// </summary>
    bool TryCancel(Guid jobId);

    /// <summary>
    /// Remove o job do registro e descarta o CancellationTokenSource.
    /// Deve ser chamado no finally do ProcessJobAsync para evitar memory leaks.
    /// </summary>
    void Remove(Guid jobId);
}
