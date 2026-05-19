using System.Collections.Concurrent;

namespace BackgroundTaskApi.Services;

/// <summary>
/// Implementação do registro de CancellationTokenSource por job.
///
/// Usa ConcurrentDictionary para segurança em cenários concorrentes
/// (múltiplos jobs processados em paralelo, múltiplas requisições de cancelamento).
/// </summary>
public class JobCancellationRegistry : IJobCancellationRegistry
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _sources = new();

    public CancellationToken Register(Guid jobId, CancellationToken linkedToken)
    {
        // CancellationTokenSource.CreateLinkedTokenSource vincula dois tokens:
        // - Se linkedToken (stoppingToken do host) for cancelado → este token também é cancelado
        // - Se este token for cancelado via TryCancel() → não afeta linkedToken
        var cts = CancellationTokenSource.CreateLinkedTokenSource(linkedToken);
        _sources[jobId] = cts;
        return cts.Token;
    }

    public bool TryCancel(Guid jobId)
    {
        if (_sources.TryGetValue(jobId, out var cts))
        {
            cts.Cancel();
            return true;
        }
        return false; // Job ainda não foi defileirado (status Pending)
    }

    public void Remove(Guid jobId)
    {
        if (_sources.TryRemove(jobId, out var cts))
            cts.Dispose(); // Libera recursos do CancellationTokenSource
    }
}
