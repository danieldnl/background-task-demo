import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import { interval, switchMap } from 'rxjs';
import { JobExecution } from '../models/job.model';

/**
 * Serviço responsável pelas chamadas HTTP à API de jobs.
 * Usado pela tela de Polling e também pela tela de SignalR
 * para criar novos jobs e para carregamento inicial da lista.
 */
@Injectable({ providedIn: 'root' })
export class JobService {
  private readonly http    = inject(HttpClient);
  private readonly baseUrl = '/api/jobs';

  /**
   * Cria um novo job via POST.
   * O backend retorna imediatamente com { id, status: 'Pending' }
   * SEM aguardar o processamento em background terminar.
   */
  startJob() {
    return this.http.post<{ id: string; status: string }>(this.baseUrl, {});
  }

  /** Busca todos os jobs (snapshot único). */
  getJobs() {
    return this.http.get<JobExecution[]>(this.baseUrl);
  }

  /** Solicita o cancelamento de um job Pending ou Running. */
  cancelJob(id: string) {
    return this.http.post<{ message: string }>(`${this.baseUrl}/${id}/cancel`, {});
  }

  /**
   * Observable de polling: emite a lista de jobs a cada 2 segundos.
   *
   * Como funciona:
   *   1. interval(2000) emite um número a cada 2 segundos: 0, 1, 2, ...
   *   2. switchMap cancela a requisição anterior se ainda não terminou
   *      e dispara uma nova requisição GET.
   *   3. O componente subscreve e atualiza a UI a cada emissão.
   *
   * switchMap é preferível a mergeMap aqui porque garante que respostas
   * fora de ordem (request #2 chegando antes de #1) não sobrescrevam
   * dados mais recentes.
   */
  pollJobs$() {
    return interval(2000).pipe(
      switchMap(() => this.getJobs())
    );
  }
}
