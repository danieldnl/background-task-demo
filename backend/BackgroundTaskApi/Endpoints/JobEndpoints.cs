using BackgroundTaskApi.Data;
using BackgroundTaskApi.Hubs;
using BackgroundTaskApi.Models;
using BackgroundTaskApi.Services;
using Dapper;
using Microsoft.AspNetCore.SignalR;

namespace BackgroundTaskApi.Endpoints;

/// <summary>
/// Endpoints Minimal API para gerenciamento de jobs de processamento.
/// Registrado via MapJobEndpoints() extension method no Program.cs.
/// </summary>
public static class JobEndpoints
{
    public static IEndpointRouteBuilder MapJobEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/jobs").WithTags("Jobs");

        // ─────────────────────────────────────────────────────────────────────
        // POST /api/jobs
        // Cria um novo job, persiste no SQLite e enfileira no Channel<Guid>.
        // ⚡ RETORNA IMEDIATAMENTE — não aguarda o processamento terminar.
        // ─────────────────────────────────────────────────────────────────────
        group.MapPost("/", async (
            IBackgroundTaskQueue queue,
            IDbConnectionFactory dbFactory,
            ILogger<Program>     logger) =>
        {
            var job = new JobExecution();

            using var connection = dbFactory.CreateConnection();
            connection.Open();
            await connection.ExecuteAsync(
                """
                INSERT INTO JobExecutions (Id, Status, Progress, StartedAt, CompletedAt, Message)
                VALUES (@Id, @Status, @Progress, @StartedAt, @CompletedAt, @Message)
                """,
                new { job.Id, job.Status, job.Progress, job.StartedAt, job.CompletedAt, job.Message });

            // Enfileira o ID para ser processado pelo JobProcessorService
            await queue.EnqueueAsync(job.Id);

            logger.LogInformation("Job {JobId} criado e enfileirado.", job.Id);

            // Retorna 201 Created com o ID e status inicial — imediatamente
            return Results.Created($"/api/jobs/{job.Id}", ToDto(job));
        })
        .WithName("CreateJob")
        .WithSummary("Cria e enfileira um novo job de processamento em background")
        .Produces<object>(StatusCodes.Status201Created);

        // ─────────────────────────────────────────────────────────────────────
        // GET /api/jobs
        // Lista todos os jobs, do mais recente ao mais antigo.
        // Usado pela tela de Polling para atualizar o estado a cada 2 segundos.
        // ─────────────────────────────────────────────────────────────────────
        group.MapGet("/", async (IDbConnectionFactory dbFactory) =>
        {
            using var connection = dbFactory.CreateConnection();
            connection.Open();
            var jobs = await connection.QueryAsync<JobExecution>(
                "SELECT * FROM JobExecutions ORDER BY StartedAt DESC");

            return Results.Ok(jobs.Select(ToDto));
        })
        .WithName("GetJobs")
        .WithSummary("Lista todos os jobs (usado pelo polling do Angular)")
        .Produces<IEnumerable<object>>(StatusCodes.Status200OK);

        // ─────────────────────────────────────────────────────────────────────
        // GET /api/jobs/{id}
        // Retorna estado de um job específico.
        // ─────────────────────────────────────────────────────────────────────
        group.MapGet("/{id:guid}", async (Guid id, IDbConnectionFactory dbFactory) =>
        {
            using var connection = dbFactory.CreateConnection();
            connection.Open();
            var job = await connection.QuerySingleOrDefaultAsync<JobExecution>(
                "SELECT * FROM JobExecutions WHERE Id = @Id", new { Id = id });

            return job is null
                ? Results.NotFound(new { message = $"Job '{id}' não encontrado." })
                : Results.Ok(ToDto(job));
        })
        .WithName("GetJob")
        .WithSummary("Retorna o estado atual de um job específico")
        .Produces<object>(StatusCodes.Status200OK)
        .Produces(StatusCodes.Status404NotFound);

        // ─────────────────────────────────────────────────────────────────────
        // POST /api/jobs/{id}/cancel
        // Cancela um job Pending ou Running.
        //
        // Dois cenários:
        //   Running → cancela via IJobCancellationRegistry (CancellationTokenSource)
        //             O JobProcessorService detecta o cancelamento e atualiza o banco.
        //   Pending → ainda não foi iniciado (não está no registry).
        //             Atualiza o banco diretamente e notifica via SignalR.
        // ─────────────────────────────────────────────────────────────────────
        group.MapPost("/{id:guid}/cancel", async (
            Guid                     id,
            IJobCancellationRegistry registry,
            IHubContext<ProgressHub> hubContext,
            IDbConnectionFactory     dbFactory,
            ILogger<Program>         logger) =>
        {
            using var connection = dbFactory.CreateConnection();
            connection.Open();

            var job = await connection.QuerySingleOrDefaultAsync<JobExecution>(
                "SELECT * FROM JobExecutions WHERE Id = @Id", new { Id = id });

            if (job is null)
                return Results.NotFound(new { message = $"Job '{id}' não encontrado." });

            if (job.Status is not (JobStatus.Pending or JobStatus.Running))
                return Results.BadRequest(new
                {
                    message = $"Job não pode ser cancelado no estado '{job.Status}'. " +
                              "Apenas jobs Pending ou Running podem ser cancelados."
                });

            // Tenta cancelar via CancellationTokenSource (job em execução)
            bool wasRunning = registry.TryCancel(id);

            if (!wasRunning)
            {
                // Job ainda está Pending na fila: atualiza o banco diretamente.
                // O JobProcessorService irá verificar o status ao defilar e pular o job.
                job.Status      = JobStatus.Cancelled;
                job.CompletedAt = DateTime.UtcNow;
                job.Message     = "Cancelado pelo usuário antes de iniciar.";

                await connection.ExecuteAsync(
                    """
                    UPDATE JobExecutions
                    SET Status = @Status, CompletedAt = @CompletedAt, Message = @Message
                    WHERE Id = @Id
                    """,
                    new { job.Status, job.CompletedAt, job.Message, job.Id });

                // Notifica clientes SignalR imediatamente (para jobs Pending)
                await hubContext.Clients.All.SendAsync("ProgressUpdated", ToDto(job));
            }
            // Para jobs Running: o JobProcessorService receberá o OperationCanceledException,
            // atualizará o banco e notificará via SignalR automaticamente.

            logger.LogInformation(
                "Cancelamento solicitado para job {JobId} (wasRunning: {WasRunning}).", id, wasRunning);

            return Results.Accepted(value: new { message = "Cancelamento solicitado com sucesso." });
        })
        .WithName("CancelJob")
        .WithSummary("Cancela um job Pending ou Running")
        .Produces<object>(StatusCodes.Status202Accepted)
        .Produces(StatusCodes.Status400BadRequest)
        .Produces(StatusCodes.Status404NotFound);

        return app;
    }

    /// <summary>Converte JobExecution para o DTO anônimo serializado na resposta JSON.</summary>
    private static object ToDto(JobExecution job) => new
    {
        id          = job.Id,
        status      = job.Status.ToString(),
        progress    = job.Progress,
        startedAt   = job.StartedAt,
        completedAt = job.CompletedAt,
        message     = job.Message
    };
}
