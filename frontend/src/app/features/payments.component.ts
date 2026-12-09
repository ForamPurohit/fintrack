import { CurrencyPipe } from '@angular/common';
import { Component, OnDestroy, OnInit, computed, inject, signal } from '@angular/core';
import { FormsModule, NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { ApiService, describeError } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { ImportResult, Invoice, Payment } from '../core/models';

@Component({
  selector: 'ft-payments',
  standalone: true,
  imports: [CurrencyPipe, ReactiveFormsModule, FormsModule],
  template: `
    <h1>Payments</h1>

    @if (auth.canWrite) {
      <form class="sheet create" [formGroup]="form" (ngSubmit)="record()">
        <h2>Record a payment</h2>
        <p class="hint">Payments are matched to open invoices in the background, usually within a few seconds.</p>
        <div class="fields">
          <label>Amount <input formControlName="amount" type="number" min="0.01" step="0.01" /></label>
          <label>Received on <input formControlName="receivedOn" type="date" /></label>
          <label>Bank reference <input formControlName="reference" placeholder="EFT INV-1042" /></label>
          <label>Currency <select formControlName="currency"><option>CAD</option><option>USD</option></select></label>
        </div>
        @if (formError()) { <p class="error" role="alert">{{ formError() }}</p> }
        <button type="submit" [disabled]="form.invalid">Record payment</button>
      </form>
    }

    @if (auth.canWrite) {
      <section class="sheet create">
        <h2>Import a bank statement</h2>
        <p class="hint">Upload a CSV export from your bank with date, amount and reference columns. Only deposits are imported, and importing the same file twice is safe.</p>
        <label class="file">
          <input type="file" accept=".csv,text/csv" (change)="pick($event)" [disabled]="importing()" />
        </label>
        @if (importing()) { <p class="hint">Importing…</p> }
        @if (importResult(); as r) {
          <p>
            <strong>{{ r.imported }}</strong> payments imported
            @if (r.duplicates) {, {{ r.duplicates }} already imported before}
            @if (r.debitsSkipped) {, {{ r.debitsSkipped }} withdrawals skipped}.
          </p>
          @if (r.errors.length) {
            <ul class="import-errors">
              @for (e of r.errors; track e.lineNumber) { <li>Line {{ e.lineNumber }}: {{ e.message }}</li> }
            </ul>
          }
        }
      </section>
    }

    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

    @if (review().length > 0) {
      <section class="sheet queue">
        <h2>Needs review</h2>
        @for (p of review(); track p.id) {
          <div class="item">
            <div>
              <strong class="num">{{ p.amount | currency: p.currency : 'symbol-narrow' }}</strong>
              <span class="hint"> {{ p.reference || 'No reference' }}, received {{ p.receivedOn }}</span>
              <p class="reason">{{ p.reviewReason }}</p>
            </div>
            @if (auth.canApprove) {
              <div class="resolve">
                <label>Match to invoice
                  <select [(ngModel)]="choice[p.id]" [ngModelOptions]="{ standalone: true }">
                    <option value="">Choose…</option>
                    @for (i of openInvoices(); track i.id) {
                      <option [value]="i.id">{{ i.invoiceNumber }}: {{ i.total | currency: i.currency : 'symbol-narrow' }}</option>
                    }
                  </select>
                </label>
                <button type="button" [disabled]="!choice[p.id]" (click)="resolve(p)">Match payment</button>
              </div>
            }
          </div>
        }
      </section>
    }

    <section class="sheet table-wrap">
      @if (payments().length === 0) {
        <p class="hint">No payments recorded yet.</p>
      } @else {
        <table>
          <thead><tr><th>Received</th><th class="num">Amount</th><th>Reference</th><th>Status</th></tr></thead>
          <tbody>
            @for (p of payments(); track p.id) {
              <tr>
                <td>{{ p.receivedOn }}</td>
                <td class="num">{{ p.amount | currency: p.currency : 'symbol-narrow' }}</td>
                <td>{{ p.reference }}</td>
                <td><span [class]="'status ' + p.status">{{ label(p) }}</span></td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    h1 { margin-bottom: 1.5rem; }
    .create, .queue { display: grid; gap: 1rem; margin-bottom: 1.5rem; }
    .create p { margin: 0; }
    .fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 1rem; }
    .create button { justify-self: start; }
    .queue { border-left: 4px solid var(--review); }
    .item { display: flex; justify-content: space-between; gap: 1.5rem; flex-wrap: wrap; padding-top: 1rem; border-top: 1px solid var(--rule); }
    .item:first-of-type { border-top: 0; padding-top: 0; }
    .reason { margin: 0.25rem 0 0; color: var(--review); font-size: 0.9rem; }
    .resolve { display: flex; align-items: end; gap: 0.75rem; }
    .create p { margin: 0; }
    .import-errors { margin: 0; padding-left: 1.2rem; color: var(--overdue); font-size: 0.9rem; }
  `],
})
export class PaymentsComponent implements OnInit, OnDestroy {
  private readonly api = inject(ApiService);
  readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly payments = signal<Payment[]>([]);
  readonly openInvoices = signal<Invoice[]>([]);
  readonly review = computed(() => this.payments().filter(p => p.status === 'NeedsReview'));
  readonly error = signal('');
  readonly formError = signal('');
  readonly importing = signal(false);
  readonly importResult = signal<ImportResult | null>(null);
  choice: Record<string, string> = {};
  private poll?: ReturnType<typeof setInterval>;

  readonly form = this.fb.group({
    amount: [0, [Validators.required, Validators.min(0.01)]],
    receivedOn: [new Date().toISOString().slice(0, 10), Validators.required],
    reference: [''],
    currency: ['CAD'],
  });

  ngOnInit(): void {
    this.load();
    // Light polling so users see asynchronous matches land without refreshing.
    this.poll = setInterval(() => {
      if (this.payments().some(p => p.status === 'Unmatched')) this.load();
    }, 3000);
  }

  ngOnDestroy(): void { clearInterval(this.poll); }

  load(): void {
    this.api.payments().subscribe({ next: p => this.payments.set(p), error: e => this.error.set(describeError(e)) });
    this.api.invoices().subscribe({
      next: i => this.openInvoices.set(i.filter(x => x.status === 'Draft' || x.status === 'Approved')),
    });
  }

  record(): void {
    this.formError.set('');
    const v = this.form.getRawValue();
    this.api.recordPayment({ ...v, reference: v.reference || null }).subscribe({
      next: p => {
        this.payments.update(list => [p, ...list]);
        this.form.patchValue({ amount: 0, reference: '' });
      },
      error: e => this.formError.set(describeError(e)),
    });
  }

  pick(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    if (!file) return;
    this.importing.set(true);
    this.importResult.set(null);
    this.error.set('');
    this.api.importStatement(file).subscribe({
      next: r => { this.importResult.set(r); this.importing.set(false); input.value = ''; this.load(); },
      error: e => { this.error.set(describeError(e)); this.importing.set(false); input.value = ''; },
    });
  }

  resolve(p: Payment): void {
    this.api.resolvePayment(p.id, this.choice[p.id]).subscribe({
      next: () => { delete this.choice[p.id]; this.load(); },
      error: e => this.error.set(describeError(e)),
    });
  }

  label(p: Payment): string {
    return p.status === 'NeedsReview' ? 'Needs review' : p.status === 'Unmatched' ? 'Matching…' : 'Matched';
  }
}
