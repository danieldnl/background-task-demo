import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { Subscription }                          from 'rxjs';
import { MatButtonModule }                       from '@angular/material/button';
import { MatIconModule }                         from '@angular/material/icon';
import { MatProgressSpinnerModule }              from '@angular/material/progress-spinner';
import { MatDividerModule }                      from '@angular/material/divider';
import { MatTooltipModule }                      from '@angular/material/tooltip';
import { JobService }                            from '../../services/job.service';
import { JobExecution }                          from '../../models/job.model';
import { JobCardComponent }                      from '../job-card/job-card.component';

/**
 * Tela 1 — Polling HTTP
 *
 * Abordagem: o Angular consulta GET /api/jobs a cada 2 segundos.
 * O servidor simplesmente responde com o estado atual do banco (SQLite).
 * Não há conexão persistente — cada poll é uma requisição HTTP independente.
 *
 * Implementação RxJS:
 *   pollJobs$() = interval(2000).pipe(switchMap(() => getJobs()))
 *   - interval(2000): temporizador que emite 0, 1, 2, ... a cada 2s
 *   - switchMap: cancela requisição anterior e dispara nova a cada tick
 *   - subscribe() no ngOnInit, unsubscribe() no ngOnDestroy (evita memory leak)
 */
@Component({
  selector:   'app-polling-dashboard',
  standalone: true,
  imports:    [MatButtonModule, MatIconModule, MatProgressSpinnerModule,
               MatDividerModule, MatTooltipModule, JobCardComponent],
  styles: [`
    .dashboard  { padding: 24px; max-width: 860px; margin: 0 auto; }
    .top-bar    { display: flex; justify-content: space-between; align-items: flex-start; margin-bottom: 20px; }
    h2          { margin: 0 0 4px; font-size: 1.5rem; }
    .subtitle   { color: #666; font-size: 0.88rem; }
    .indicator  { display: flex; align-items: center; gap: 6px; font-size: 0.8rem;
                  color: #1976d2; margin-top: 6px; }
    .empty      { text-align: center; padding: 56px 0; color: #aaa; }
    .empty mat-icon { font-size: 52px; width: 52px; height: 52px; color: #ddd; display: block;
                      margin: 0 auto 12px; }
  `],
  template: `
    <div class="dashboard">
      <div class="top-bar">
        <div>
          <h2>Abordagem 1 — Polling HTTP</h2>
          <p class="subtitle">
            Angular consulta <code>GET /api/jobs</code> a cada <strong>2 segundos</strong>.
            Cada requisição é independente; não há conexão persistente.
          </p>
          @if (jobs.length > 0) {
            <div class="indicator">
              <mat-spinner diameter="14" />
              Atualizando a cada 2s...
            </div>
          }
        </div>
        <button mat-raised-button color="primary"
                matTooltip="Inicia um novo job de ~30s em background"
                (click)="startJob()"
                [disabled]="starting">
          <mat-icon>play_arrow</mat-icon>
          {{ starting ? 'Criando...' : 'Iniciar Processo' }}
        </button>
      </div>

      <mat-divider style="margin-bottom: 20px" />

      @if (jobs.length === 0) {
        <div class="empty">
          <mat-icon>inbox</mat-icon>
          <p>Nenhum job iniciado. Clique em <strong>Iniciar Processo</strong> para começar.</p>
        </div>
      }

      @for (job of jobs; track job.id) {
        <app-job-card [job]="job" (cancelRequested)="onCancel($event)" />
      }
    </div>
  `,
})
export class PollingDashboardComponent implements OnInit, OnDestroy {
  private readonly jobService = inject(JobService);

  jobs:    JobExecution[] = [];
  starting = false;

  private pollingSubscription?: Subscription;

  ngOnInit(): void {
    /**
     * Inicia o polling ao entrar na tela.
     * pollJobs$() emite a cada 2s via interval + switchMap.
     * Cada emissão substitui toda a lista de jobs (snapshot do banco).
     */
    this.pollingSubscription = this.jobService.pollJobs$().subscribe({
      next:  jobs => (this.jobs = jobs),
      error: err  => console.error('[Polling] Erro ao buscar jobs:', err),
    });
  }

  ngOnDestroy(): void {
    // Cancela o polling ao sair da tela — evita requisições desnecessárias
    this.pollingSubscription?.unsubscribe();
  }

  startJob(): void {
    this.starting = true;
    this.jobService.startJob().subscribe({
      next:  () => (this.starting = false),
      error: err => { console.error('[Polling] Erro ao criar job:', err); this.starting = false; },
    });
  }

  /** Solicita o cancelamento de um job. O próximo ciclo de polling trará o status atualizado. */
  onCancel(id: string): void {
    this.jobService.cancelJob(id).subscribe({
      error: err => console.error('[Polling] Erro ao cancelar job:', err),
    });
  }
}
