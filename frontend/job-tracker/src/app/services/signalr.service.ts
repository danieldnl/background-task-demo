import { Injectable, inject } from '@angular/core';
import { HttpClient } from '@angular/common/http';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { BehaviorSubject } from 'rxjs';
import { JobExecution } from '../models/job.model';

/**
 * Serviço que gerencia a conexão WebSocket com o ProgressHub do backend via SignalR.
 *
 * Fluxo:
 *   1. connect() inicia o handshake WebSocket com /hubs/progress
 *   2. Ao conectar, carrega jobs existentes via HTTP para popular jobs$
 *   3. O backend EMPURRA (push) o evento "ProgressUpdated" a cada atualização
 *   4. O listener do evento atualiza o BehaviorSubject jobs$
 *   5. Os componentes assinam jobs$ e recebem dados em tempo real
 *
 * Reconexão automática:
 *   withAutomaticReconnect([0, 2000, 5000, 10000]) tenta reconectar
 *   imediatamente, depois em 2s, 5s e 10s antes de desistir.
 */
@Injectable({ providedIn: 'root' })
export class SignalrService {
  private readonly http = inject(HttpClient);

  private hubConnection!: HubConnection;
  private initialized = false;

  /** Lista de jobs atualizada em tempo real via eventos SignalR. */
  readonly jobs$ = new BehaviorSubject<JobExecution[]>([]);

  /** Estado atual da conexão WebSocket para exibição na UI. */
  readonly connectionState$ = new BehaviorSubject<'Conectado' | 'Reconectando...' | 'Desconectado'>('Desconectado');

  /**
   * Inicia a conexão com o hub SignalR.
   * Idempotente: não tenta reconectar se já estiver conectado.
   */
  connect(): void {
    if (this.initialized) return;
    this.initialized = true;

    this.hubConnection = new HubConnectionBuilder()
      .withUrl('/hubs/progress')                        // Mapeado em Program.cs
      .withAutomaticReconnect([0, 2000, 5000, 10000])   // Estratégia de backoff
      .configureLogging(LogLevel.Warning)
      .build();

    // ─── Eventos de ciclo de vida da conexão ─────────────────────────────────
    this.hubConnection.onreconnecting(() =>
      this.connectionState$.next('Reconectando...')
    );
    this.hubConnection.onreconnected(() =>
      this.connectionState$.next('Conectado')
    );
    this.hubConnection.onclose(() => {
      this.connectionState$.next('Desconectado');
      this.initialized = false; // Permite chamar connect() novamente se necessário
    });

    // ─── Listener do evento de progresso ─────────────────────────────────────
    // "ProgressUpdated" é o nome do evento enviado pelo JobProcessorService
    // via IHubContext<ProgressHub>.Clients.All.SendAsync("ProgressUpdated", ...)
    this.hubConnection.on('ProgressUpdated', (updatedJob: JobExecution) => {
      const current = this.jobs$.value;
      const index   = current.findIndex(j => j.id === updatedJob.id);

      if (index >= 0) {
        // Substitui o job existente (atualização imutável do array)
        const next = [...current];
        next[index] = updatedJob;
        this.jobs$.next(next);
      } else {
        // Novo job desconhecido: adiciona no início da lista
        this.jobs$.next([updatedJob, ...current]);
      }
    });

    // ─── Inicia a conexão WebSocket ───────────────────────────────────────────
    this.hubConnection
      .start()
      .then(() => {
        this.connectionState$.next('Conectado');
        this.loadInitialJobs(); // Popula lista com jobs já existentes no banco
      })
      .catch(err => {
        console.error('[SignalR] Falha ao conectar:', err);
        this.connectionState$.next('Desconectado');
        this.initialized = false;
      });
  }

  /** Encerra a conexão WebSocket (se conectado). */
  disconnect(): void {
    if (this.hubConnection?.state === HubConnectionState.Connected) {
      this.hubConnection.stop();
    }
  }

  /**
   * Carrega os jobs existentes no banco ao conectar.
   * Necessário para que a tela SignalR mostre jobs iniciados
   * em outras sessões ou antes da conexão ser estabelecida.
   */
  private loadInitialJobs(): void {
    this.http.get<JobExecution[]>('/api/jobs').subscribe({
      next:  jobs => this.jobs$.next(jobs),
      error: err  => console.error('[SignalR] Falha ao carregar jobs iniciais:', err),
    });
  }
}
