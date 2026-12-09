import { of } from 'rxjs';
import { AuditEntry, Dashboard, ImportResult, Invoice, Payment } from '../core/models';

/** Stand-in for AuthService so specs never touch Keycloak. Flip the flags to act as different roles. */
export class FakeAuth {
  username = 'alice';
  canWrite = true;
  canApprove = true;
  logout = jest.fn();
  token = jest.fn().mockResolvedValue('test-token');
  init = jest.fn().mockResolvedValue(undefined);
  hasRole = jest.fn().mockReturnValue(true);

  static admin(): FakeAuth { return new FakeAuth(); }
  static accountant(): FakeAuth { const a = new FakeAuth(); a.username = 'bob'; a.canApprove = false; return a; }
  static viewer(): FakeAuth { const a = new FakeAuth(); a.username = 'vic'; a.canWrite = false; a.canApprove = false; return a; }
}

export function fakeApi() {
  return {
    dashboard: jest.fn().mockReturnValue(of(dashboard())),
    invoices: jest.fn().mockReturnValue(of([] as Invoice[])),
    taxPreview: jest.fn().mockReturnValue(of({ subtotal: 100, gst: 0, pst: 0, hst: 13, total: 113 })),
    createInvoice: jest.fn(),
    approveInvoice: jest.fn(),
    exportInvoices: jest.fn(),
    payments: jest.fn().mockReturnValue(of([] as Payment[])),
    recordPayment: jest.fn(),
    resolvePayment: jest.fn(),
    importStatement: jest.fn(),
    audit: jest.fn().mockReturnValue(of([] as AuditEntry[])),
  };
}
export type FakeApi = ReturnType<typeof fakeApi>;

const isoInDays = (n: number) => { const d = new Date(); d.setDate(d.getDate() + n); return d.toISOString().slice(0, 10); };

export const invoice = (o: Partial<Invoice> = {}): Invoice => ({
  id: 'inv-1', invoiceNumber: 'INV-1001', vendorName: 'Northern Supply', province: 'ON', currency: 'CAD',
  subtotal: 500, gst: 0, pst: 0, hst: 65, total: 565, dueDate: isoInDays(30), status: 'Draft', ...o,
});

export const payment = (o: Partial<Payment> = {}): Payment => ({
  id: 'pay-1', amount: 565, currency: 'CAD', reference: 'EFT INV-1001', receivedOn: '2026-10-20',
  status: 'Matched', matchedInvoiceId: 'inv-1', reviewReason: null, ...o,
});

export const dashboard = (o: Partial<Dashboard> = {}): Dashboard => ({
  openInvoices: 3, openAmount: 1695, overdueInvoices: 1, paymentsNeedingReview: 2, paidThisMonth: 565, ...o,
});

export const importResult = (o: Partial<ImportResult> = {}): ImportResult => ({
  imported: 4, duplicates: 0, debitsSkipped: 1, errors: [], ...o,
});

export { isoInDays };

/** Text content with whitespace collapsed, for readable assertions. */
export const text = (el: Element | null) => (el?.textContent ?? '').replace(/\s+/g, ' ').trim();
