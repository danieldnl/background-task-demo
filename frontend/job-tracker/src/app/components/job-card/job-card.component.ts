import { ChangeDetectionStrategy, Component, EventEmitter, Input, Output } from '@angular/core';
import { DatePipe, NgClass }                        from '@angular/common';
import { MatCardModule }                            from '@angular/material/card';
import { MatProgressBarModule }                     from '@angular/material/progress-bar';
import { MatIconModule }                            from '@angular/material/icon';
import { MatButtonModule }                          from '@angular/material/button';
import { MatTooltipModule }                         from '@angular/material/tooltip';
import { JobExecution, JobStatus }                  from '../../models/job.model';

/**
 * Card de progresso reutilizável.
 * Exibe: ID do job, badge de status, barra de progresso, porcentagem e mensagem.
 * Usado tanto na tela de Polling quanto na tela de SignalR.
 *
 * OnPush: só re-renderiza quando a referência de @Input job mudar,
 * o que ocorre a cada nova emissão dos observables nas dashboards.
 */
@Component({
  selector:         'app-job-card',
  standalone:       true,
  changeDetection:  ChangeDetectionStrategy.OnPush,
  imports:          [DatePipe, NgClass, MatCardModule, MatProgressBarModule, MatIconModule, MatButtonModule, MatTooltipModule],
  styles: [`
    .job-card {
      margin-bottom: 14px;
      transition: box-shadow .2s ease;
      border-left: 4px solid #ccc;
    }
    .job-card.running   { border-left-color: #1976d2; }
    .job-card.completed { border-left-color: #388e3c; }
    .job-card.failed    { border-left-color: #d32f2f; }
    .job-card.cancelled { border-left-color: #880e4f; }

    .header-row {
      display: flex;
      justify-content: space-between;
      align-items: center;
    }
    .job-id {
      font-family: monospace;
      font-size: 0.88rem;
      color: #555;
    }
    .badge {
      display: inline-flex;
      align-items: center;
      gap: 4px;
      border-radius: 12px;
      padding: 2px 10px;
      font-size: 0.75rem;
      font-weight: 600;
    }
    .badge.pending   { background: #fff3e0; color: #e65100; }
    .badge.running   { background: #e3f2fd; color: #1565c0; }
    .badge.completed { background: #e8f5e9; color: #2e7d32; }
    .badge.failed    { background: #ffebee; color: #b71c1c; }
    .badge.cancelled { background: #fce4ec; color: #880e4f; }

    .header-actions {
      display: flex;
      align-items: center;
      gap: 4px;
    }

    .progress-row {
      display: flex;
      align-items: center;
      gap: 12px;
      margin-top: 10px;
    }
    mat-progress-bar { flex: 1; border-radius: 4px; }
    .pct {
      font-weight: 700;
      font-size: 1.1rem;
      min-width: 46px;
      text-align: right;
    }
    .msg { font-size: 0.83rem; color: #666; margin-top: 6px; }
    .done-at { font-size: 0.78rem; color: #999; margin-top: 4px; }
  `],
  template: `
    <mat-card class="job-card" [ngClass]="job.status.toLowerCase()">
      <mat-card-header>
        <mat-card-title>
          <div class="header-row">
            <span class="job-id">
              <mat-icon style="vertical-align:middle;font-size:14px;width:14px;height:14px">tag</mat-icon>
              {{ job.id.slice(0, 8) }}…
            </span>
            <div class="header-actions">
              <span class="badge" [ngClass]="job.status.toLowerCase()">
                <mat-icon style="font-size:12px;width:12px;height:12px">{{ statusIcon }}</mat-icon>
                {{ statusLabel }}
              </span>
              @if (job.status === 'Running' || job.status === 'Pending') {
                <button mat-icon-button color="warn"
                        (click)="cancelRequested.emit(job.id)"
                        matTooltip="Cancelar este job"
                        style="width:28px;height:28px;line-height:28px;">
                  <mat-icon style="font-size:18px;width:18px;height:18px">cancel</mat-icon>
                </button>
              }
            </div>
          </div>
        </mat-card-title>
        <mat-card-subtitle>
          Iniciado: {{ job.startedAt | date:'dd/MM/yy HH:mm:ss':'UTC' }}
        </mat-card-subtitle>
      </mat-card-header>

      <mat-card-content>
        <div class="progress-row">
          <mat-progress-bar
            [mode]="job.status === 'Pending' ? 'query' : 'determinate'"
            [value]="job.progress"
            [color]="progressColor">
          </mat-progress-bar>
          <span class="pct">{{ job.progress }}%</span>
        </div>

        <p class="msg">{{ job.message }}</p>

        @if (job.completedAt) {
          <p class="done-at">
            Concluído: {{ job.completedAt | date:'dd/MM/yy HH:mm:ss':'UTC' }}
          </p>
        }
      </mat-card-content>
    </mat-card>
  `,
})
export class JobCardComponent {
  @Input({ required: true }) job!: JobExecution;

  /** Emitido quando o usuário clica em "Cancelar". Passa o ID do job. */
  @Output() cancelRequested = new EventEmitter<string>();

  get statusLabel(): string {
    return {
      Pending:   'Aguardando',
      Running:   'Em andamento',
      Completed: 'Concluído',
      Failed:    'Falhou',
      Cancelled: 'Cancelado',
    }[this.job.status] ?? this.job.status;
  }

  get statusIcon(): string {
    return {
      Pending:   'hourglass_empty',
      Running:   'sync',
      Completed: 'check_circle',
      Failed:    'error',
      Cancelled: 'cancel',
    }[this.job.status] ?? 'help';
  }

  get progressColor(): 'primary' | 'accent' | 'warn' {
    if (this.job.status === JobStatus.Completed) return 'primary';
    if (this.job.status === JobStatus.Failed)    return 'warn';
    if (this.job.status === JobStatus.Cancelled) return 'warn';
    return 'accent';
  }
}
