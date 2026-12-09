import { CurrencyPipe } from '@angular/common';
import { Component, OnInit, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { forkJoin } from 'rxjs';
import { ApiService, describeError } from '../core/api.service';
import { Dashboard, Payment } from '../core/models';

@Component({
  selector: 'ft-dashboard',
  standalone: true,
  imports: [CurrencyPipe, RouterLink],
  template: `
    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }
    @if (data(); as d) {
      <section class="headline">
        <h1>{{ d.openAmount | currency: 'CAD' : 'symbol-narrow' }} outstanding across {{ d.openInvoices }} invoices</h1>
        <p class="hint">{{ d.paidThisMonth | currency: 'CAD' : 'symbol-narrow' }} reconciled this month.</p>
      </section>

      <section class="sheet strip-sheet" aria-label="Payment reconciliation">
        <h2>Payments by status</h2>
        @if (mix().total === 0) {
          <p class="hint">No payments yet. <a routerLink="/payments">Record a payment</a> to see it matched automatically.</p>
        } @else {
          <div class="strip" role="img" [attr.aria-label]="mix().label">
            <span class="seg matched" [style.flex-grow]="mix().matched"></span>
            <span class="seg review" [style.flex-grow]="mix().review"></span>
            <span class="seg open" [style.flex-grow]="mix().unmatched"></span>
          </div>
          <dl class="legend">
            <div><dt class="status Matched">Matched</dt><dd>{{ mix().matched }}</dd></div>
            <div><dt class="status NeedsReview">Needs review</dt><dd>{{ mix().review }}</dd></div>
            <div><dt class="status">Waiting to match</dt><dd>{{ mix().unmatched }}</dd></div>
          </dl>
        }
      </section>

      <section class="figures">
        <a class="sheet figure" routerLink="/invoices">
          <span class="num big" [class.alert]="d.overdueInvoices > 0">{{ d.overdueInvoices }}</span>
          <span>overdue invoices</span>
        </a>
        <a class="sheet figure" routerLink="/payments">
          <span class="num big" [class.warn]="d.paymentsNeedingReview > 0">{{ d.paymentsNeedingReview }}</span>
          <span>payments to review</span>
        </a>
      </section>
    }
  `,
  styles: [`
    .headline { margin-bottom: 2rem; max-width: 38ch; }
    .headline h1 { font-size: 2.25rem; }
    .strip-sheet { display: grid; gap: 1rem; margin-bottom: 1.5rem; }
    .strip { display: flex; height: 14px; border-radius: 7px; overflow: hidden; background: var(--rule); }
    .seg { flex-basis: 0; }
    .seg.matched { background: var(--matched); }
    .seg.review { background: var(--review); }
    .seg.open { background: var(--open); }
    .legend { display: flex; gap: 2rem; margin: 0; flex-wrap: wrap; }
    .legend div { display: flex; gap: 0.5rem; align-items: baseline; }
    .legend dd { margin: 0; font-variant-numeric: tabular-nums; font-weight: 600; }
    .figures { display: grid; grid-template-columns: repeat(auto-fit, minmax(220px, 1fr)); gap: 1.5rem; }
    .figure { display: flex; align-items: baseline; gap: 0.75rem; color: var(--ink); text-decoration: none; }
    .figure:hover { border-color: var(--ink); }
    .big { font-size: 2rem; font-weight: 600; text-align: left; }
    .big.alert { color: var(--overdue); }
    .big.warn { color: var(--review); }
  `],
})
export class DashboardComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly data = signal<Dashboard | null>(null);
  readonly payments = signal<Payment[]>([]);
  readonly error = signal('');

  readonly mix = computed(() => {
    const p = this.payments();
    const matched = p.filter(x => x.status === 'Matched').length;
    const review = p.filter(x => x.status === 'NeedsReview').length;
    const unmatched = p.length - matched - review;
    return {
      matched, review, unmatched, total: p.length,
      label: `${matched} matched, ${review} need review, ${unmatched} waiting to match`,
    };
  });

  ngOnInit(): void {
    forkJoin({ d: this.api.dashboard(), p: this.api.payments() }).subscribe({
      next: ({ d, p }) => { this.data.set(d); this.payments.set(p); },
      error: e => this.error.set(describeError(e)),
    });
  }
}
