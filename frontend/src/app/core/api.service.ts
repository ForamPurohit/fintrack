import { HttpClient, HttpErrorResponse, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';
import { environment } from '../../environments/environment';
import { AuditEntry, Dashboard, ImportResult, Invoice, Payment, Province, TaxBreakdown } from './models';

@Injectable({ providedIn: 'root' })
export class ApiService {
  private readonly http = inject(HttpClient);
  private readonly base = environment.apiUrl;

  dashboard(): Observable<Dashboard> { return this.http.get<Dashboard>(`${this.base}/dashboard`); }

  invoices(status?: string): Observable<Invoice[]> {
    let params = new HttpParams().set('pageSize', 100);
    if (status) params = params.set('status', status);
    return this.http.get<Invoice[]>(`${this.base}/invoices`, { params });
  }

  taxPreview(subtotal: number, province: Province): Observable<TaxBreakdown> {
    const params = new HttpParams().set('subtotal', subtotal).set('province', province);
    return this.http.get<TaxBreakdown>(`${this.base}/invoices/tax-preview`, { params });
  }

  createInvoice(body: {
    invoiceNumber: string; vendorName: string; province: Province; subtotal: number; dueDate: string; currency: string;
  }): Observable<Invoice> {
    return this.http.post<Invoice>(`${this.base}/invoices`, body);
  }

  approveInvoice(id: string): Observable<Invoice> {
    return this.http.post<Invoice>(`${this.base}/invoices/${id}/approve`, {});
  }

  payments(): Observable<Payment[]> { return this.http.get<Payment[]>(`${this.base}/payments`); }

  recordPayment(body: { amount: number; receivedOn: string; reference: string | null; currency: string }): Observable<Payment> {
    return this.http.post<Payment>(`${this.base}/payments`, body);
  }

  resolvePayment(id: string, invoiceId: string): Observable<Payment> {
    return this.http.post<Payment>(`${this.base}/payments/${id}/resolve`, { invoiceId });
  }

  importStatement(file: File): Observable<ImportResult> {
    const form = new FormData();
    form.append('file', file, file.name);
    return this.http.post<ImportResult>(`${this.base}/payments/import`, form);
  }

  exportInvoices(): Observable<Blob> {
    return this.http.get(`${this.base}/invoices/export`, { responseType: 'blob' });
  }

  audit(filters: { actor?: string; action?: string; before?: string }): Observable<AuditEntry[]> {
    let params = new HttpParams().set('take', 100);
    for (const [k, v] of Object.entries(filters)) if (v) params = params.set(k, v);
    return this.http.get<AuditEntry[]>(`${this.base}/audit`, { params });
  }
}

/** Turns API errors into a sentence that tells the user what to do next. */
export function describeError(err: unknown): string {
  if (err instanceof HttpErrorResponse) {
    if (err.status === 0) return 'The FinTrack API is unreachable. Check that the api container is running.';
    if (err.status === 403) return 'Your role does not allow this action. Ask an admin for access.';
    if (err.status === 413) return 'That file is too large. Split the statement and import each part.';
    const body = err.error as { error?: string; detail?: string; errors?: Record<string, string[]> } | null;
    if (body?.error) return body.error;
    if (body?.detail) return body.detail;
    if (body?.errors) return Object.values(body.errors).flat().join(' ');
  }
  return 'Something went wrong. Try again, and check the API logs if it keeps happening.';
}
