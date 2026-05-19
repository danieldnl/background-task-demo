namespace BackgroundTaskApi.Services;

/// <summary>
/// Contrato da fila de jobs em background.
/// Permite enfileirar (produzir) e desenfileirar (consumir) IDs de jobs.
/// </summary>
public interface IBackgroundTaskQueue
{
    /// <summary>Adiciona um job ID na fila para processamento.</summary>
    ValueTask EnqueueAsync(Guid jobId, CancellationToken cancellationToken = default);

    /// <summary>Aguarda e retorna o próximo job ID disponível na fila.</summary>
    ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken);
}
