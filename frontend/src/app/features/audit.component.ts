import { DatePipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ApiService, describeError } from '../core/api.service';
import { AuditEntry } from '../core/models';

/** Admin-only record of who changed what. Supports PIPEDA accountability reviews. */
@Component({
  selector: 'ft-audit',
  standalone: true,
  imports: [DatePipe, FormsModule],
  template: `
    <h1>Activity</h1>
    <p class="hint intro">Every change in your organization, newest first. Entries cannot be edited or deleted.</p>

    <form class="sheet filters" (ngSubmit)="search()">
      <label>Person <input name="actor" [(ngModel)]="actor" placeholder="alice" /></label>
      <label>Action starts with <input name="action" [(ngModel)]="action" placeholder="invoice." /></label>
      <button type="submit">Filter</button>
      @if (actor || action) { <button type="button" class="quiet" (click)="clear()">Clear</button> }
    </form>

    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

    <section class="sheet table-wrap">
      @if (entries().length === 0) {
        <p class="hint">No activity matches these filters.</p>
      } @else {
        <table>
          <thead><tr><th>When</th><th>Person</th><th>Action</th><th>Record</th></tr></thead>
          <tbody>
            @for (e of entries(); track e.id) {
              <tr>
                <td class="when">{{ e.at | date: 'MMM d, h:mm a' }}</td>
                <td>{{ e.actor }}</td>
                <td>{{ describe(e.action) }}</td>
                <td class="hint">{{ e.entityType }} {{ e.entityId.slice(0, 8) }}</td>
              </tr>
            }
          </tbody>
        </table>
        @if (entries().length >= 100) {
          <button type="button" class="quiet more" (click)="more()">Show older activity</button>
        }
      }
    </section>
  `,
  styles: [`
    .intro { margin: 0.25rem 0 1.5rem; }
    .filters { display: flex; flex-wrap: wrap; gap: 1rem; align-items: end; margin-bottom: 1.5rem; }
    .when { white-space: nowrap; font-variant-numeric: tabular-nums; }
    .more { margin-top: 1rem; }
  `],
})
export class AuditComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly entries = signal<AuditEntry[]>([]);
  readonly error = signal('');
  actor = '';
  action = '';

  private static readonly labels: Record<string, string> = {
    'invoice.created': 'Created an invoice',
    'invoice.approved': 'Approved an invoice',
    'payment.recorded': 'Recorded a payment',
    'payment.matched': 'Payment matched automatically',
    'payment.needsreview': 'Payment sent to review',
    'payment.resolved_manually': 'Matched a payment by hand',
  };

  ngOnInit(): void { this.search(); }

  search(): void {
    this.api.audit({ actor: this.actor.trim(), action: this.action.trim() }).subscribe({
      next: e => this.entries.set(e),
      error: e => this.error.set(describeError(e)),
    });
  }

  more(): void {
    const oldest = this.entries().at(-1)?.at;
    this.api.audit({ actor: this.actor.trim(), action: this.action.trim(), before: oldest }).subscribe({
      next: e => this.entries.update(list => [...list, ...e]),
      error: e => this.error.set(describeError(e)),
    });
  }

  clear(): void { this.actor = ''; this.action = ''; this.search(); }

  describe(action: string): string {
    if (action.startsWith('payments.imported:')) return `Imported ${action.split(':')[1]} payments from a bank statement`;
    return AuditComponent.labels[action] ?? action;
  }
}
