using System.Data;
using BackgroundTaskApi.Data;
using BackgroundTaskApi.Hubs;
using BackgroundTaskApi.Models;
using Dapper;
using Microsoft.AspNetCore.SignalR;

namespace BackgroundTaskApi.Services;

/// <summary>
/// Serviço de background que consome jobs da fila e os processa de forma assíncrona.
///
/// Herda de BackgroundService (IHostedService) — é iniciado automaticamente pelo
/// host do ASP.NET Core e vive durante todo o ciclo de vida da aplicação.
///
/// Estratégia de concorrência:
///   - O loop principal AGUARDA (await) na fila para obter um job ID.
///   - Ao receber um ID, dispara ProcessJobAsync com "fire-and-forget" (sem await).
///   - Isso permite que MÚLTIPLOS jobs sejam processados simultaneamente.
///
/// Acesso ao banco via Dapper + IDbConnectionFactory (Singleton).
/// Cada job abre sua própria IDbConnection — sem concorrência no acesso ao BD.
/// </summary>
public class JobProcessorService : BackgroundService
{
    private readonly IBackgroundTaskQueue         _queue;
    private readonly IDbConnectionFactory         _dbFactory;
    private readonly IHubContext<ProgressHub>     _hubContext;
    private readonly IJobCancellationRegistry     _cancellationRegistry;
    private readonly ILogger<JobProcessorService> _logger;

    public JobProcessorService(
        IBackgroundTaskQueue          queue,
        IDbConnectionFactory          dbFactory,
        IHubContext<ProgressHub>      hubContext,
        IJobCancellationRegistry      cancellationRegistry,
        ILogger<JobProcessorService>  logger)
    {
        _queue                = queue;
        _dbFactory            = dbFactory;
        _hubContext           = hubContext;
        _cancellationRegistry = cancellationRegistry;
        _logger               = logger;
    }

    /// <summary>
    /// Loop principal: aguarda jobs na fila e os processa em paralelo (fire-and-forget).
    /// </summary>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("JobProcessorService iniciado — aguardando jobs na fila...");

        while (!stoppingToken.IsCancellationRequested)
        {
            Guid jobId;
            try
            {
                // Aguarda assincronamente pelo próximo job na fila.
                // DequeueAsync bloqueia até que um item seja enfileirado.
                jobId = await _queue.DequeueAsync(stoppingToken);
            }
            catch (OperationCanceledException)
            {
                // Aplicação está sendo encerrada — sai do loop normalmente.
                break;
            }

            // ⚡ CHAVE: não aguardamos ProcessJobAsync, permitindo processar
            // múltiplos jobs simultaneamente sem bloquear o loop da fila.
            _ = ProcessJobAsync(jobId, stoppingToken);
        }

        _logger.LogInformation("JobProcessorService encerrado.");
    }

    /// <summary>
    /// Simula um longo processamento para um job específico.
    /// Atualiza o progresso no SQLite via Dapper e notifica clientes via SignalR a cada etapa.
    /// Uma única IDbConnection é mantida aberta durante todo o processamento do job.
    /// </summary>
    private async Task ProcessJobAsync(Guid jobId, CancellationToken stoppingToken)
    {
        _logger.LogInformation("▶  Job {JobId} — processamento iniciado.", jobId);

        // Abre uma conexão exclusiva para este job.
        // IDbConnection é IDisposable — "using" garante o fechamento ao final.
        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        var job = await connection.QuerySingleOrDefaultAsync<JobExecution>(
            "SELECT * FROM JobExecutions WHERE Id = @Id", new { Id = jobId });

        if (job is null)
        {
            _logger.LogWarning("Job {JobId} não encontrado no banco.", jobId);
            return;
        }

        // Job pode ter sido cancelado enquanto aguardava na fila (status Pending).
        // O endpoint de cancelamento o marca diretamente como Cancelled no banco.
        if (job.Status == JobStatus.Cancelled)
        {
            _logger.LogInformation("Job {JobId} já cancelado antes de iniciar — pulando.", jobId);
            return;
        }

        // Registra um CancellationToken individual vinculado ao stoppingToken do host.
        var jobToken = _cancellationRegistry.Register(jobId, stoppingToken);

        // Muda status para Running e notifica clientes imediatamente
        job.Status  = JobStatus.Running;
        job.Message = "Processando...";
        await UpdateJobAsync(connection, job);
        await NotifyClientsAsync(job);

        try
        {
            const int totalSteps = 20; // 20 etapas × 1.5s = ~30s por job

            for (int step = 1; step <= totalSteps; step++)
            {
                // Usa jobToken: cancela por usuário OU por shutdown da aplicação
                jobToken.ThrowIfCancellationRequested();

                // Simula trabalho real (processamento de dados, chamada externa, etc.)
                await Task.Delay(1500, jobToken);

                job.Progress = (step * 100) / totalSteps;
                job.Message  = step < totalSteps
                    ? $"Executando etapa {step} de {totalSteps}..."
                    : "Concluído com sucesso!";

                if (step == totalSteps)
                {
                    job.Status      = JobStatus.Completed;
                    job.CompletedAt = DateTime.UtcNow;
                }

                // Persiste progresso no SQLite e notifica via SignalR
                await UpdateJobAsync(connection, job);
                await NotifyClientsAsync(job);

                _logger.LogInformation(
                    "   Job {JobId} | {Progress,3}% | Etapa {Step:D2}/{Total:D2} | {Message}",
                    jobId, job.Progress, step, totalSteps, job.Message);
            }

            _logger.LogInformation("✔  Job {JobId} — concluído com sucesso.", jobId);
        }
        catch (OperationCanceledException)
        {
            // stoppingToken cancelado = shutdown da aplicação
            // jobToken cancelado (mas não stoppingToken) = cancelamento do usuário
            var isShutdown = stoppingToken.IsCancellationRequested;

            job.Status      = isShutdown ? JobStatus.Failed : JobStatus.Cancelled;
            job.CompletedAt = DateTime.UtcNow;
            job.Message     = isShutdown
                ? "Cancelado durante o shutdown da aplicação."
                : "Cancelado pelo usuário.";

            await UpdateJobAsync(connection, job);
            await NotifyClientsAsync(job);

            _logger.LogWarning(
                isShutdown ? "✖  Job {JobId} cancelado (shutdown)." : "✖  Job {JobId} cancelado pelo usuário.",
                jobId);
        }
        catch (Exception ex)
        {
            job.Status      = JobStatus.Failed;
            job.CompletedAt = DateTime.UtcNow;
            job.Message     = "Erro inesperado durante o processamento.";
            await UpdateJobAsync(connection, job);
            await NotifyClientsAsync(job);
            _logger.LogError(ex, "✖  Job {JobId} — erro durante processamento.", jobId);
        }
        finally
        {
            // Sempre remove do registro para liberar o CancellationTokenSource
            _cancellationRegistry.Remove(jobId);
        }
    }

    /// <summary>Persiste Status, Progress, CompletedAt e Message no SQLite via Dapper.</summary>
    private static Task UpdateJobAsync(IDbConnection connection, JobExecution job)
        => connection.ExecuteAsync(
            """
            UPDATE JobExecutions
            SET Status = @Status, Progress = @Progress, CompletedAt = @CompletedAt, Message = @Message
            WHERE Id = @Id
            """,
            new { job.Status, job.Progress, job.CompletedAt, job.Message, job.Id });

    /// <summary>
    /// Envia atualização de progresso para TODOS os clientes SignalR conectados.
    /// O IHubContext permite ao código fora do Hub invocar métodos nos clientes.
    /// </summary>
    private Task NotifyClientsAsync(JobExecution job)
        => _hubContext.Clients.All.SendAsync("ProgressUpdated", new
        {
            id          = job.Id,
            status      = job.Status.ToString(),
            progress    = job.Progress,
            startedAt   = job.StartedAt,
            completedAt = job.CompletedAt,
            message     = job.Message
        });
}
