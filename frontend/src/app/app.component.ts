import { Component, inject } from '@angular/core';
import { RouterLink, RouterLinkActive, RouterOutlet } from '@angular/router';
import { AuthService } from './core/auth.service';

@Component({
  selector: 'ft-root',
  standalone: true,
  imports: [RouterOutlet, RouterLink, RouterLinkActive],
  template: `
    <header class="bar">
      <a class="brand" routerLink="/">FinTrack</a>
      <nav aria-label="Main">
        <a routerLink="/" routerLinkActive="on" [routerLinkActiveOptions]="{ exact: true }">Overview</a>
        <a routerLink="/invoices" routerLinkActive="on">Invoices</a>
        <a routerLink="/payments" routerLinkActive="on">Payments</a>
        @if (auth.canApprove) { <a routerLink="/audit" routerLinkActive="on">Activity</a> }
      </nav>
      <div class="who">
        <span>{{ auth.username }}</span>
        <button class="quiet" type="button" (click)="auth.logout()">Sign out</button>
      </div>
    </header>
    <main><router-outlet /></main>
  `,
  styles: [`
    .bar { display: flex; align-items: center; gap: 2rem; padding: 0.75rem 2rem; background: var(--sheet); border-bottom: 2px solid var(--ink); flex-wrap: wrap; }
    .brand { font-family: 'IBM Plex Serif', Georgia, serif; font-size: 1.3rem; color: var(--ink); text-decoration: none; }
    nav { display: flex; gap: 1.5rem; flex: 1; }
    nav a { color: var(--ink-soft); text-decoration: none; padding: 0.25rem 0; border-bottom: 2px solid transparent; }
    nav a.on { color: var(--ink); border-bottom-color: var(--ink); }
    .who { display: flex; align-items: center; gap: 0.75rem; color: var(--ink-soft); font-size: 0.9rem; }
    main { max-width: 1120px; margin: 0 auto; padding: 2rem; }
    @media (max-width: 640px) { .bar, main { padding: 1rem; } }
  `],
})
export class AppComponent {
  readonly auth = inject(AuthService);
}
