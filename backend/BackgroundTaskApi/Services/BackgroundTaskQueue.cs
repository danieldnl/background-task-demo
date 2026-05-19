using System.Threading.Channels;

namespace BackgroundTaskApi.Services;

/// <summary>
/// Implementação da fila de jobs usando System.Threading.Channels.
///
/// Channel<T> é a solução .NET nativa para produtor-consumidor assíncrono,
/// sem necessidade de ferramentas externas como Redis ou RabbitMQ.
///
/// - BoundedChannelOptions: limita a fila a 100 slots (backpressure)
/// - FullMode.Wait: produtor aguarda se a fila estiver cheia (evita perda)
/// - Singleton: compartilhado entre endpoints (produtor) e BackgroundService (consumidor)
/// </summary>
public class BackgroundTaskQueue : IBackgroundTaskQueue
{
    private readonly Channel<Guid> _channel;

    public BackgroundTaskQueue()
    {
        var options = new BoundedChannelOptions(capacity: 100)
        {
            FullMode = BoundedChannelFullMode.Wait
        };
        _channel = Channel.CreateBounded<Guid>(options);
    }

    /// <summary>Enfileira um job ID. Aguarda se a fila estiver cheia.</summary>
    public ValueTask EnqueueAsync(Guid jobId, CancellationToken cancellationToken = default)
        => _channel.Writer.WriteAsync(jobId, cancellationToken);

    /// <summary>Aguarda e retorna o próximo job ID. Bloqueia assincronamente se vazio.</summary>
    public ValueTask<Guid> DequeueAsync(CancellationToken cancellationToken)
        => _channel.Reader.ReadAsync(cancellationToken);
}
