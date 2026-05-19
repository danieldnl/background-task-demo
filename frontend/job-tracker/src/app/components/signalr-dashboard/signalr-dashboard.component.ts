import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { AsyncPipe, NgClass }                    from '@angular/common';
import { MatButtonModule }                       from '@angular/material/button';
import { MatIconModule }                         from '@angular/material/icon';
import { MatDividerModule }                      from '@angular/material/divider';
import { MatTooltipModule }                      from '@angular/material/tooltip';
import { SignalrService }                        from '../../services/signalr.service';
import { JobService }                            from '../../services/job.service';
import { JobCardComponent }                      from '../job-card/job-card.component';

/**
 * Tela 2 — WebSockets via SignalR
 *
 * Abordagem: o Angular mantém uma conexão WebSocket persistente com o backend.
 * O servidor EMPURRA (push) eventos "ProgressUpdated" ao cliente sempre que
 * o progresso de um job mudar — sem necessidade de o cliente perguntar.
 *
 * Implementação:
 *   - SignalrService mantém a HubConnection e um BehaviorSubject<JobExecution[]>
 *   - connect() é chamado no ngOnInit e é idempotente (não reconecta se já conectado)
 *   - jobs$ é exibido via async pipe — sem subscribe/unsubscribe manual
 *   - connectionState$ exibe o estado atual da conexão WebSocket
 *
 * Diferença visual em relação ao Polling:
 *   - As barras de progresso avançam imediatamente ao receber o evento
 *   - Não há delay de até 2s como no polling
 *   - Indicador de conexão (ponto verde/laranja/vermelho) mostra o estado do WebSocket
 */
@Component({
  selector:   'app-signalr-dashboard',
  standalone: true,
  imports:    [AsyncPipe, NgClass, MatButtonModule, MatIconModule,
               MatDividerModule, MatTooltipModule, JobCardComponent],
  styles: [`
    .dashboard    { padding: 24px; max-width: 860px; margin: 0 auto; }
    .top-bar      { display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 20px; }
    h2            { margin: 0 0 4px; font-size: 1.5rem; }
    .subtitle     { color: #666; font-size: 0.88rem; }
    .conn-status  { display: flex; align-items: center; gap: 7px; font-size: 0.8rem; margin-top: 6px; }
    .dot          { width: 9px; height: 9px; border-radius: 50%; flex-shrink: 0; }
    .dot.connected    { background: #43a047; box-shadow: 0 0 0 2px #c8e6c9; }
    .dot.reconectando { background: #fb8c00; box-shadow: 0 0 0 2px #ffe0b2; }
    .dot.desconectado { background: #e53935; box-shadow: 0 0 0 2px #ffcdd2; }
    .empty        { text-align: center; padding: 56px 0; color: #aaa; }
    .empty mat-icon { font-size: 52px; width: 52px; height: 52px; color: #ddd;
                      display: block; margin: 0 auto 12px; }
  `],
  template: `
    <div class="dashboard">
      <div class="top-bar">
        <div>
          <h2>Abordagem 2 — WebSockets (SignalR)</h2>
          <p class="subtitle">
            O servidor <strong>empurra</strong> atualizações em tempo real via WebSocket.
            Sem polling — o cliente só recebe dados quando algo muda.
          </p>
          @if (connectionState$ | async; as state) {
            <div class="conn-status">
              <div class="dot" [ngClass]="state.toLowerCase().replace('...','')"></div>
              <span>{{ state }}</span>
            </div>
          }
        </div>
        <button mat-raised-button color="accent"
                matTooltip="Inicia um novo job de ~30s em background"
                (click)="startJob()"
                [disabled]="starting">
          <mat-icon>bolt</mat-icon>
          {{ starting ? 'Criando...' : 'Iniciar Processo' }}
        </button>
      </div>

      <mat-divider style="margin-bottom: 20px" />

      @if (jobs$ | async; as jobs) {
        @if (jobs.length === 0) {
          <div class="empty">
            <mat-icon>bolt</mat-icon>
            <p>Nenhum job iniciado. Clique em <strong>Iniciar Processo</strong> para começar.</p>
          </div>
        }
        @for (job of jobs; track job.id) {
          <app-job-card [job]="job" (cancelRequested)="onCancel($event)" />
        }
      }
    </div>
  `,
})
export class SignalrDashboardComponent implements OnInit, OnDestroy {
  private readonly signalrService = inject(SignalrService);
  private readonly jobService     = inject(JobService);

  readonly jobs$            = this.signalrService.jobs$;
  readonly connectionState$ = this.signalrService.connectionState$;

  starting = false;

  ngOnInit(): void {
    // Conecta ao hub — idempotente: seguro chamar várias vezes
    this.signalrService.connect();
  }

  ngOnDestroy(): void {
    // Conexão permanece ativa ao navegar para outra tela.
    // Em produção, chame disconnect() se quiser liberar o recurso ao sair.
  }

  startJob(): void {
    this.starting = true;
    this.jobService.startJob().subscribe({
      next:  () => (this.starting = false),
      error: err => { console.error('[SignalR] Erro ao criar job:', err); this.starting = false; },
    });
  }

  /** Solicita o cancelamento de um job. O SignalR trará o status Cancelled em tempo real. */
  onCancel(id: string): void {
    this.jobService.cancelJob(id).subscribe({
      error: err => console.error('[SignalR] Erro ao cancelar job:', err),
    });
  }
}
