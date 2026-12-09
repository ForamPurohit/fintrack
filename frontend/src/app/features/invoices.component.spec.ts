import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed, fakeAsync, tick } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { FakeApi, FakeAuth, fakeApi, invoice, isoInDays, text } from '../testing/fakes';
import { InvoicesComponent } from './invoices.component';

describe('InvoicesComponent', () => {
  let api: FakeApi;
  let fixture: ComponentFixture<InvoicesComponent>;
  let el: HTMLElement;

  function render(auth = FakeAuth.admin()) {
    TestBed.configureTestingModule({
      imports: [InvoicesComponent],
      providers: [{ provide: ApiService, useValue: api }, { provide: AuthService, useValue: auth }],
    });
    fixture = TestBed.createComponent(InvoicesComponent);
    fixture.detectChanges();
    el = fixture.nativeElement;
    return fixture.componentInstance;
  }

  const rows = () => Array.from(el.querySelectorAll('tbody tr'));
  const fill = (c: InvoicesComponent) =>
    c.form.patchValue({ invoiceNumber: 'INV-2001', vendorName: 'Maple Paper', province: 'BC', subtotal: 200, currency: 'CAD' });

  beforeEach(() => (api = fakeApi()));

  it('lists invoices with totals and status', () => {
    api.invoices.mockReturnValue(of([invoice(), invoice({ id: 'inv-2', invoiceNumber: 'INV-1002', status: 'Paid', total: 113 })]));
    render();

    expect(rows()).toHaveLength(2);
    expect(text(rows()[0])).toContain('INV-1001');
    expect(text(rows()[0])).toContain('$565.00');
    expect(text(rows()[1])).toContain('Paid');
  });

  it('shows an empty state that points to the form', () => {
    render();
    expect(text(el.querySelector('.table-wrap .hint'))).toContain('No invoices yet');
  });

  it('marks unpaid invoices past their due date as overdue', () => {
    api.invoices.mockReturnValue(of([
      invoice({ id: 'a', dueDate: isoInDays(-2), status: 'Approved' }),
      invoice({ id: 'b', dueDate: isoInDays(-2), status: 'Paid' }),
    ]));
    const c = render();

    expect(text(rows()[0])).toContain('Overdue');
    expect(rows()[0].querySelector('td.overdue')).not.toBeNull();
    expect(text(rows()[1])).not.toContain('Overdue');
    expect(c.isOverdue(invoice({ dueDate: isoInDays(1), status: 'Draft' }))).toBe(false);
  });

  it('offers approval only to admins and only for drafts', () => {
    api.invoices.mockReturnValue(of([invoice({ id: 'd' }), invoice({ id: 'p', status: 'Approved' })]));
    render(FakeAuth.admin());
    expect(rows()[0].querySelector('button')).not.toBeNull();
    expect(rows()[1].querySelector('button')).toBeNull();
  });

  it('hides approval from accountants', () => {
    api.invoices.mockReturnValue(of([invoice()]));
    render(FakeAuth.accountant());
    expect(rows()[0].querySelector('button')).toBeNull();
  });

  it('hides the create form from viewers', () => {
    render(FakeAuth.viewer());
    expect(el.querySelector('form')).toBeNull();
  });

  it('approves a draft and updates the row in place', () => {
    api.invoices.mockReturnValue(of([invoice()]));
    api.approveInvoice.mockReturnValue(of(invoice({ status: 'Approved' })));
    render();

    (rows()[0].querySelector('button') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(api.approveInvoice).toHaveBeenCalledWith('inv-1');
    expect(text(rows()[0])).toContain('Approved');
  });

  it('keeps the submit button disabled until the form is valid', () => {
    const c = render();
    const submit = () => el.querySelector('form button[type=submit]') as HTMLButtonElement;

    expect(submit().disabled).toBe(true);
    fill(c);
    fixture.detectChanges();
    expect(submit().disabled).toBe(false);

    c.form.patchValue({ subtotal: 0 });
    fixture.detectChanges();
    expect(submit().disabled).toBe(true);
  });

  it('creates an invoice, puts it at the top and resets the form but keeps the province', () => {
    const created = invoice({ id: 'new', invoiceNumber: 'INV-2001' });
    api.invoices.mockReturnValue(of([invoice()]));
    api.createInvoice.mockReturnValue(of(created));
    const c = render();
    fill(c);
    fixture.detectChanges();

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    fixture.detectChanges();

    expect(api.createInvoice).toHaveBeenCalledWith(expect.objectContaining({ invoiceNumber: 'INV-2001', province: 'BC', subtotal: 200 }));
    expect(text(rows()[0])).toContain('INV-2001');
    expect(c.form.controls.invoiceNumber.value).toBe('');
    expect(c.form.controls.province.value).toBe('BC');
    expect(c.saving()).toBe(false);
  });

  it('shows the server reason when creation fails', () => {
    api.createInvoice.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 409, error: { error: 'Invoice INV-2001 already exists.' } })));
    const c = render();
    fill(c);

    c.create();
    fixture.detectChanges();

    expect(text(el.querySelector('form [role=alert]'))).toBe('Invoice INV-2001 already exists.');
    expect(c.saving()).toBe(false);
  });

  it('previews tax from the server once typing pauses', fakeAsync(() => {
    const c = render();
    api.taxPreview.mockReturnValue(of({ subtotal: 200, gst: 10, pst: 14, hst: 0, total: 224 }));

    c.form.patchValue({ subtotal: 150, province: 'BC' });
    tick(100);
    c.form.patchValue({ subtotal: 200 });
    tick(300);
    fixture.detectChanges();

    expect(api.taxPreview).toHaveBeenCalledTimes(1);
    expect(api.taxPreview).toHaveBeenCalledWith(200, 'BC');
    expect(text(el.querySelector('.preview'))).toContain('Total $224.00');
  }));

  it('does not ask for a preview while the subtotal is zero', fakeAsync(() => {
    const c = render();
    c.form.patchValue({ vendorName: 'x' });
    tick(300);
    expect(api.taxPreview).not.toHaveBeenCalled();
  }));

  it('downloads the CSV export as a dated file', () => {
    const blob = new Blob(['a,b']);
    api.exportInvoices.mockReturnValue(of(blob));
    const createObjectURL = jest.fn().mockReturnValue('blob:x');
    const revokeObjectURL = jest.fn();
    Object.assign(URL, { createObjectURL, revokeObjectURL });
    const click = jest.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => {});
    const c = render();

    (el.querySelector('.title-row button') as HTMLButtonElement).click();

    expect(createObjectURL).toHaveBeenCalledWith(blob);
    expect(click).toHaveBeenCalled();
    expect(revokeObjectURL).toHaveBeenCalledWith('blob:x');
    expect(c.downloading()).toBe(false);
    click.mockRestore();
  });

  it('reports a failed download', () => {
    api.exportInvoices.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    const c = render();

    c.download();
    fixture.detectChanges();

    expect(text(el.querySelector('[role=alert]'))).toContain('Ask an admin');
    expect(c.downloading()).toBe(false);
  });
});
