import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed, discardPeriodicTasks, fakeAsync, tick } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuthService } from '../core/auth.service';
import { FakeApi, FakeAuth, fakeApi, importResult, invoice, payment, text } from '../testing/fakes';
import { PaymentsComponent } from './payments.component';

describe('PaymentsComponent', () => {
  let api: FakeApi;
  let fixture: ComponentFixture<PaymentsComponent>;
  let el: HTMLElement;

  function render(auth = FakeAuth.admin()) {
    TestBed.configureTestingModule({
      imports: [PaymentsComponent],
      providers: [{ provide: ApiService, useValue: api }, { provide: AuthService, useValue: auth }],
    });
    fixture = TestBed.createComponent(PaymentsComponent);
    fixture.detectChanges();
    el = fixture.nativeElement;
    return fixture.componentInstance;
  }

  const fileEvent = (file?: File) => {
    const input = { files: file ? [file] : [], value: 'C:\\fakepath\\oct.csv' };
    return { event: { target: input } as unknown as Event, input };
  };

  beforeEach(() => (api = fakeApi()));
  afterEach(() => fixture?.destroy());

  it('lists payments with friendly status labels', () => {
    api.payments.mockReturnValue(of([
      payment({ id: '1', status: 'Matched' }),
      payment({ id: '2', status: 'Unmatched' }),
      payment({ id: '3', status: 'NeedsReview', reviewReason: 'No open invoice with this amount.' }),
    ]));
    render();

    const labels = Array.from(el.querySelectorAll('tbody td:last-child')).map(text);
    expect(labels).toEqual(['Matched', 'Matching…', 'Needs review']);
  });

  it('records a payment, sending a blank reference as null', () => {
    const recorded = payment({ id: 'new', status: 'Unmatched', amount: 42 });
    api.recordPayment.mockReturnValue(of(recorded));
    const c = render();
    c.form.patchValue({ amount: 42, reference: '' });

    c.record();
    fixture.detectChanges();

    expect(api.recordPayment).toHaveBeenCalledWith(expect.objectContaining({ amount: 42, reference: null, currency: 'CAD' }));
    expect(c.payments()[0]).toEqual(recorded);
    expect(c.form.controls.amount.value).toBe(0);
  });

  it('shows why recording failed', () => {
    api.recordPayment.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 400, error: { errors: { Amount: ['Amount must be positive.'] } } })));
    const c = render();
    c.form.patchValue({ amount: 5 });

    c.record();
    fixture.detectChanges();

    expect(text(el.querySelector('form [role=alert]'))).toBe('Amount must be positive.');
  });

  it('shows the review queue with the reason for each payment', () => {
    api.payments.mockReturnValue(of([payment({ id: 'r', status: 'NeedsReview', reviewReason: '2 open invoices share this amount.' })]));
    api.invoices.mockReturnValue(of([invoice({ id: 'open', status: 'Approved' }), invoice({ id: 'paid', status: 'Paid' })]));
    render();

    expect(text(el.querySelector('.queue .reason'))).toBe('2 open invoices share this amount.');
    const options = Array.from(el.querySelectorAll('.queue option')).map(o => (o as HTMLOptionElement).value);
    expect(options).toEqual(['', 'open']);   // paid invoices are not offered
  });

  it('lets an admin match a reviewed payment by hand', () => {
    api.payments.mockReturnValue(of([payment({ id: 'r', status: 'NeedsReview' })]));
    api.invoices.mockReturnValue(of([invoice({ id: 'open', status: 'Approved' })]));
    api.resolvePayment.mockReturnValue(of(payment({ id: 'r' })));
    const c = render();
    const button = () => el.querySelector('.resolve button') as HTMLButtonElement;

    expect(button().disabled).toBe(true);
    c.choice['r'] = 'open';
    fixture.detectChanges();
    expect(button().disabled).toBe(false);

    button().click();

    expect(api.resolvePayment).toHaveBeenCalledWith('r', 'open');
    expect(c.choice['r']).toBeUndefined();
    expect(api.payments).toHaveBeenCalledTimes(2);   // reloaded
  });

  it('hides manual matching from accountants and all forms from viewers', () => {
    api.payments.mockReturnValue(of([payment({ id: 'r', status: 'NeedsReview' })]));
    render(FakeAuth.accountant());
    expect(el.querySelector('.queue')).not.toBeNull();
    expect(el.querySelector('.resolve')).toBeNull();
    fixture.destroy();
    TestBed.resetTestingModule();

    render(FakeAuth.viewer());
    expect(el.querySelector('form')).toBeNull();
    expect(el.querySelector('input[type=file]')).toBeNull();
  });

  it('imports a bank statement and summarises the result', () => {
    api.importStatement.mockReturnValue(of(importResult({
      imported: 3, duplicates: 2, debitsSkipped: 1,
      errors: [{ lineNumber: 7, message: "'x' is not a date in YYYY-MM-DD format." }],
    })));
    const c = render();
    const file = new File(['csv'], 'oct.csv');
    const { event, input } = fileEvent(file);

    c.pick(event);
    fixture.detectChanges();

    expect(api.importStatement).toHaveBeenCalledWith(file);
    const summary = text(el.querySelector('.create p:not(.hint)'));
    expect(summary).toContain('3 payments imported');
    expect(summary).toContain('2 already imported before');
    expect(summary).toContain('1 withdrawals skipped');
    expect(text(el.querySelector('.import-errors'))).toBe("Line 7: 'x' is not a date in YYYY-MM-DD format.");
    expect(input.value).toBe('');        // same file can be chosen again
    expect(c.importing()).toBe(false);
  });

  it('reports a rejected import', () => {
    api.importStatement.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 413 })));
    const c = render();

    c.pick(fileEvent(new File(['x'], 'big.csv')).event);
    fixture.detectChanges();

    expect(text(el.querySelector('[role=alert]'))).toContain('too large');
    expect(c.importResult()).toBeNull();
  });

  it('does nothing when the file dialog is cancelled', () => {
    const c = render();
    c.pick(fileEvent().event);
    expect(api.importStatement).not.toHaveBeenCalled();
  });

  it('polls while a payment is still being matched', fakeAsync(() => {
    api.payments.mockReturnValue(of([payment({ status: 'Unmatched' })]));
    render();
    expect(api.payments).toHaveBeenCalledTimes(1);

    tick(3000);
    expect(api.payments).toHaveBeenCalledTimes(2);

    api.payments.mockReturnValue(of([payment({ status: 'Matched' })]));
    tick(3000);   // loads the matched result
    tick(3000);   // nothing left to wait for: no more requests
    expect(api.payments).toHaveBeenCalledTimes(3);
    discardPeriodicTasks();
  }));

  it('stops polling when the page is left', fakeAsync(() => {
    api.payments.mockReturnValue(of([payment({ status: 'Unmatched' })]));
    render();
    fixture.destroy();

    tick(9000);
    expect(api.payments).toHaveBeenCalledTimes(1);
  }));
});
