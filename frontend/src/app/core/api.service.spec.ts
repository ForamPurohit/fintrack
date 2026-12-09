import { HttpErrorResponse, provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ApiService, describeError } from './api.service';

const API = 'http://localhost:5000/api';

describe('ApiService', () => {
  let api: ApiService;
  let backend: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [provideHttpClient(), provideHttpClientTesting()] });
    api = TestBed.inject(ApiService);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  it('loads the dashboard', () => {
    api.dashboard().subscribe();
    backend.expectOne({ method: 'GET', url: `${API}/dashboard` }).flush({});
  });

  it('lists invoices with a page size and optional status filter', () => {
    api.invoices().subscribe();
    api.invoices('Approved').subscribe();

    backend.expectOne(`${API}/invoices?pageSize=100`).flush([]);
    backend.expectOne(`${API}/invoices?pageSize=100&status=Approved`).flush([]);
  });

  it('asks the server for a tax preview', () => {
    api.taxPreview(250, 'QC').subscribe();
    backend.expectOne(`${API}/invoices/tax-preview?subtotal=250&province=QC`).flush({});
  });

  it('creates and approves invoices', () => {
    const body = { invoiceNumber: 'A', vendorName: 'V', province: 'ON' as const, subtotal: 1, dueDate: '2026-12-01', currency: 'CAD' };
    api.createInvoice(body).subscribe();
    api.approveInvoice('inv-9').subscribe();

    const create = backend.expectOne({ method: 'POST', url: `${API}/invoices` });
    expect(create.request.body).toEqual(body);
    create.flush({});
    backend.expectOne({ method: 'POST', url: `${API}/invoices/inv-9/approve` }).flush({});
  });

  it('downloads the invoice export as a blob', () => {
    api.exportInvoices().subscribe();
    const req = backend.expectOne(`${API}/invoices/export`);
    expect(req.request.responseType).toBe('blob');
    req.flush(new Blob(['a,b']));
  });

  it('records and resolves payments', () => {
    api.recordPayment({ amount: 10, receivedOn: '2026-10-01', reference: null, currency: 'CAD' }).subscribe();
    api.resolvePayment('pay-1', 'inv-1').subscribe();
    api.payments().subscribe();

    expect(backend.expectOne({ method: 'POST', url: `${API}/payments` }).request.body.amount).toBe(10);
    expect(backend.expectOne(`${API}/payments/pay-1/resolve`).request.body).toEqual({ invoiceId: 'inv-1' });
    backend.expectOne({ method: 'GET', url: `${API}/payments` }).flush([]);
    backend.match(() => true).forEach(r => r.flush({}));
  });

  it('uploads a bank statement as multipart form data', () => {
    const file = new File(['date,amount,reference'], 'oct.csv', { type: 'text/csv' });
    api.importStatement(file).subscribe();

    const req = backend.expectOne({ method: 'POST', url: `${API}/payments/import` });
    expect(req.request.body).toBeInstanceOf(FormData);
    expect((req.request.body as FormData).get('file')).toBeInstanceOf(File);
    req.flush({});
  });

  it('queries the audit log, skipping empty filters', () => {
    api.audit({ actor: 'bob', action: '', before: '2026-10-01T00:00:00Z' }).subscribe();
    backend.expectOne(`${API}/audit?take=100&actor=bob&before=2026-10-01T00:00:00Z`).flush([]);
  });
});

describe('describeError', () => {
  const err = (status: number, error: unknown = null) => new HttpErrorResponse({ status, error });

  it.each([
    [err(0), 'The FinTrack API is unreachable. Check that the api container is running.'],
    [err(403), 'Your role does not allow this action. Ask an admin for access.'],
    [err(413), 'That file is too large. Split the statement and import each part.'],
    [err(409, { error: 'Invoice INV-1 already exists.' }), 'Invoice INV-1 already exists.'],
    [err(400, { detail: 'Upload a .csv bank statement export.' }), 'Upload a .csv bank statement export.'],
    [err(400, { errors: { Subtotal: ['Too small.'], Currency: ['Bad.'] } }), 'Too small. Bad.'],
    [err(500), 'Something went wrong. Try again, and check the API logs if it keeps happening.'],
    [new Error('boom'), 'Something went wrong. Try again, and check the API logs if it keeps happening.'],
  ])('turns %p into a helpful sentence', (input, expected) => {
    expect(describeError(input)).toBe(expected);
  });
});
