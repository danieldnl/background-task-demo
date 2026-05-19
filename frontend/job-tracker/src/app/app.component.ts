import { Component }                                    from '@angular/core';
import { RouterOutlet, RouterLink, RouterLinkActive }    from '@angular/router';
import { MatToolbarModule }                              from '@angular/material/toolbar';
import { MatButtonModule }                               from '@angular/material/button';
import { MatIconModule }                                 from '@angular/material/icon';

/**
 * Componente raiz: exibe a toolbar de navegação e o router-outlet.
 * As duas abordagens (Polling e SignalR) são rotas separadas com lazy loading.
 */
@Component({
  selector:   'app-root',
  standalone: true,
  imports:    [RouterOutlet, RouterLink, RouterLinkActive,
               MatToolbarModule, MatButtonModule, MatIconModule],
  styles: [`
    mat-toolbar { gap: 8px; }
    .spacer     { flex: 1; }
    .version    { font-size: 0.78rem; opacity: 0.7; }
    nav         { background: #fff; border-bottom: 1px solid #e0e0e0;
                  padding: 0 24px; display: flex; gap: 4px; }
    nav button.active {
      color: #1976d2;
      border-bottom: 2px solid #1976d2;
      border-radius: 4px 4px 0 0;
    }
  `],
  template: `
    <mat-toolbar color="primary">
      <mat-icon>engineering</mat-icon>
      <span>Background Task Demo</span>
      <span class="spacer"></span>
      <span class="version">Angular 19 + .NET 10</span>
    </mat-toolbar>

    <nav>
      <button mat-button routerLink="/polling" routerLinkActive="active">
        <mat-icon>poll</mat-icon> Polling HTTP
      </button>
      <button mat-button routerLink="/signalr" routerLinkActive="active">
        <mat-icon>bolt</mat-icon> SignalR (WebSocket)
      </button>
    </nav>

    <router-outlet />
  `,
})
export class AppComponent {}
