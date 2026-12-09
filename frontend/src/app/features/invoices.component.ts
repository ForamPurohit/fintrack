import { CurrencyPipe } from '@angular/common';
import { Component, OnInit, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { debounceTime, distinctUntilChanged, filter, switchMap } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { ApiService, describeError } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { Invoice, PROVINCES, Province, TaxBreakdown } from '../core/models';

@Component({
  selector: 'ft-invoices',
  standalone: true,
  imports: [CurrencyPipe, ReactiveFormsModule],
  template: `
    <div class="title-row">
      <h1>Invoices</h1>
      <button class="quiet" type="button" (click)="download()" [disabled]="downloading()">Download CSV</button>
    </div>

    @if (auth.canWrite) {
      <form class="sheet create" [formGroup]="form" (ngSubmit)="create()">
        <h2>New invoice</h2>
        <div class="fields">
          <label>Invoice number <input formControlName="invoiceNumber" placeholder="INV-1042" /></label>
          <label>Vendor <input formControlName="vendorName" placeholder="Northern Supply Co." /></label>
          <label>Province
            <select formControlName="province">
              @for (p of provinces; track p) { <option [value]="p">{{ p }}</option> }
            </select>
          </label>
          <label>Subtotal (before tax) <input formControlName="subtotal" type="number" min="0.01" step="0.01" /></label>
          <label>Due date <input formControlName="dueDate" type="date" /></label>
          <label>Currency
            <select formControlName="currency"><option>CAD</option><option>USD</option></select>
          </label>
        </div>
        @if (preview(); as t) {
          <p class="preview num">
            GST {{ t.gst | currency }}, PST/QST {{ t.pst | currency }}, HST {{ t.hst | currency }}
            <strong>Total {{ t.total | currency }}</strong>
          </p>
        }
        @if (formError()) { <p class="error" role="alert">{{ formError() }}</p> }
        <button type="submit" [disabled]="form.invalid || saving()">Create invoice</button>
      </form>
    }

    @if (error()) { <p class="error" role="alert">{{ error() }}</p> }

    <section class="sheet table-wrap">
      @if (invoices().length === 0) {
        <p class="hint">No invoices yet. Create one above to start tracking what you owe.</p>
      } @else {
        <table>
          <thead><tr><th>Number</th><th>Vendor</th><th>Prov.</th><th class="num">Total</th><th>Due</th><th>Status</th><th></th></tr></thead>
          <tbody>
            @for (i of invoices(); track i.id) {
              <tr>
                <td>{{ i.invoiceNumber }}</td>
                <td>{{ i.vendorName }}</td>
                <td>{{ i.province }}</td>
                <td class="num">{{ i.total | currency: i.currency : 'symbol-narrow' }}</td>
                <td [class.overdue]="isOverdue(i)">{{ i.dueDate }}</td>
                <td><span [class]="'status ' + (isOverdue(i) ? 'Overdue' : i.status)">{{ isOverdue(i) ? 'Overdue' : i.status }}</span></td>
                <td>
                  @if (auth.canApprove && i.status === 'Draft') {
                    <button class="quiet" type="button" (click)="approve(i)">Approve</button>
                  }
                </td>
              </tr>
            }
          </tbody>
        </table>
      }
    </section>
  `,
  styles: [`
    .title-row { display: flex; justify-content: space-between; align-items: center; gap: 1rem; margin-bottom: 1.5rem; }
    .create { display: grid; gap: 1rem; margin-bottom: 1.5rem; }
    .fields { display: grid; grid-template-columns: repeat(auto-fit, minmax(180px, 1fr)); gap: 1rem; }
    .preview { text-align: left; margin: 0; color: var(--ink-soft); }
    .preview strong { color: var(--ink); margin-left: 0.75rem; }
    .create button { justify-self: start; }
    td.overdue { color: var(--overdue); }
  `],
})
export class InvoicesComponent implements OnInit {
  private readonly api = inject(ApiService);
  readonly auth = inject(AuthService);
  private readonly fb = inject(NonNullableFormBuilder);

  readonly provinces = PROVINCES;
  readonly invoices = signal<Invoice[]>([]);
  readonly preview = signal<TaxBreakdown | null>(null);
  readonly error = signal('');
  readonly formError = signal('');
  readonly saving = signal(false);
  readonly downloading = signal(false);

  readonly form = this.fb.group({
    invoiceNumber: ['', [Validators.required, Validators.maxLength(50)]],
    vendorName: ['', [Validators.required, Validators.maxLength(200)]],
    province: ['ON' as Province, Validators.required],
    subtotal: [0, [Validators.required, Validators.min(0.01)]],
    dueDate: [this.inDays(30), Validators.required],
    currency: ['CAD'],
  });

  constructor() {
    // Live tax preview: recalculates on the server as the subtotal or province changes.
    this.form.valueChanges.pipe(
      debounceTime(300),
      filter(v => (v.subtotal ?? 0) > 0 && !!v.province),
      distinctUntilChanged((a, b) => a.subtotal === b.subtotal && a.province === b.province),
      switchMap(v => this.api.taxPreview(v.subtotal!, v.province!)),
      takeUntilDestroyed(),
    ).subscribe({ next: t => this.preview.set(t), error: () => this.preview.set(null) });
  }

  ngOnInit(): void { this.load(); }

  load(): void {
    this.api.invoices().subscribe({ next: x => this.invoices.set(x), error: e => this.error.set(describeError(e)) });
  }

  create(): void {
    this.saving.set(true);
    this.formError.set('');
    this.api.createInvoice(this.form.getRawValue()).subscribe({
      next: inv => {
        this.invoices.update(list => [inv, ...list]);
        this.form.reset({ province: this.form.controls.province.value, currency: 'CAD', subtotal: 0, dueDate: this.inDays(30) });
        this.preview.set(null);
        this.saving.set(false);
      },
      error: e => { this.formError.set(describeError(e)); this.saving.set(false); },
    });
  }

  approve(inv: Invoice): void {
    this.api.approveInvoice(inv.id).subscribe({
      next: updated => this.invoices.update(list => list.map(i => (i.id === updated.id ? updated : i))),
      error: e => this.error.set(describeError(e)),
    });
  }

  download(): void {
    this.downloading.set(true);
    this.api.exportInvoices().subscribe({
      next: blob => {
        const url = URL.createObjectURL(blob);
        const a = document.createElement('a');
        a.href = url;
        a.download = `invoices-${new Date().toISOString().slice(0, 10)}.csv`;
        a.click();
        URL.revokeObjectURL(url);
        this.downloading.set(false);
      },
      error: e => { this.error.set(describeError(e)); this.downloading.set(false); },
    });
  }

  isOverdue(i: Invoice): boolean {
    return (i.status === 'Draft' || i.status === 'Approved') && i.dueDate < this.inDays(0);
  }

  private inDays(n: number): string {
    const d = new Date();
    d.setDate(d.getDate() + n);
    return d.toISOString().slice(0, 10);
  }
}
