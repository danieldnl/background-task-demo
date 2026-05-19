/**
 * Status de um job de processamento, espelhando o enum do backend.
 */
export enum JobStatus {
  Pending   = 'Pending',
  Running   = 'Running',
  Completed = 'Completed',
  Failed    = 'Failed',
  Cancelled = 'Cancelled',
}

/**
 * Representação de um job retornado pela API.
 * Campos em camelCase (JSON serializado pelo backend).
 */
export interface JobExecution {
  id:           string;
  status:       JobStatus;
  progress:     number;      // 0 a 100
  startedAt:    string;      // ISO 8601 UTC
  completedAt?: string;      // ISO 8601 UTC — presente apenas quando concluído/falhou
  message:      string;
}
