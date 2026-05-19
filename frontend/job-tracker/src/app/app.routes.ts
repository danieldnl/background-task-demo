import { Routes } from '@angular/router';

export const routes: Routes = [
  { path: '', redirectTo: 'polling', pathMatch: 'full' },
  {
    // Tela 1: Polling HTTP — carregamento lazy (só carrega o módulo ao navegar)
    path: 'polling',
    loadComponent: () =>
      import('./components/polling-dashboard/polling-dashboard.component')
        .then(m => m.PollingDashboardComponent),
  },
  {
    // Tela 2: SignalR WebSockets — carregamento lazy
    path: 'signalr',
    loadComponent: () =>
      import('./components/signalr-dashboard/signalr-dashboard.component')
        .then(m => m.SignalrDashboardComponent),
  },
];
