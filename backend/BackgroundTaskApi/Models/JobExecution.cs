namespace BackgroundTaskApi.Models;

/// <summary>
/// Status possíveis de um job de processamento em background.
/// </summary>
public enum JobStatus
{
    Pending   = 0,  // Criado, aguardando na fila
    Running   = 1,  // Sendo processado pelo BackgroundService
    Completed = 2,  // Concluído com sucesso
    Failed    = 3,  // Falhou por erro inesperado ou shutdown
    Cancelled = 4   // Cancelado explicitamente pelo usuário
}

/// <summary>
/// Entidade persistida no SQLite que representa uma execução de job.
/// Registra o progresso de 0 a 100% e o estado atual do processamento.
/// </summary>
public class JobExecution
{
    public Guid      Id          { get; set; } = Guid.NewGuid();
    public JobStatus Status      { get; set; } = JobStatus.Pending;
    public int       Progress    { get; set; } = 0;
    public DateTime  StartedAt   { get; set; } = DateTime.UtcNow;
    public DateTime? CompletedAt { get; set; }
    public string    Message     { get; set; } = "Aguardando processamento...";
}
