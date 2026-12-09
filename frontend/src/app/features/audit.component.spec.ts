import { HttpErrorResponse } from '@angular/common/http';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { AuditEntry } from '../core/models';
import { FakeApi, fakeApi, text } from '../testing/fakes';
import { AuditComponent } from './audit.component';

const entry = (id: number, action: string, at = '2026-10-20T15:04:00Z'): AuditEntry =>
  ({ id, actor: 'alice', action, entityType: 'Invoice', entityId: 'abcdef12-3456-7890', at });

describe('AuditComponent', () => {
  let api: FakeApi;
  let fixture: ComponentFixture<AuditComponent>;
  let el: HTMLElement;

  function render() {
    TestBed.configureTestingModule({ imports: [AuditComponent], providers: [{ provide: ApiService, useValue: api }] });
    fixture = TestBed.createComponent(AuditComponent);
    fixture.detectChanges();
    el = fixture.nativeElement;
    return fixture.componentInstance;
  }

  beforeEach(() => (api = fakeApi()));

  it('loads recent activity on open with no filters', () => {
    render();
    expect(api.audit).toHaveBeenCalledWith({ actor: '', action: '' });
  });

  it('describes actions in plain language and shortens record ids', () => {
    api.audit.mockReturnValue(of([entry(1, 'invoice.approved'), entry(2, 'payments.imported:12')]));
    render();

    const cells = Array.from(el.querySelectorAll('tbody tr')).map(r => Array.from(r.querySelectorAll('td')).map(text));
    expect(cells[0][2]).toBe('Approved an invoice');
    expect(cells[0][3]).toBe('Invoice abcdef12');
    expect(cells[1][2]).toBe('Imported 12 payments from a bank statement');
  });

  it.each([
    ['invoice.created', 'Created an invoice'],
    ['payment.recorded', 'Recorded a payment'],
    ['payment.matched', 'Payment matched automatically'],
    ['payment.needsreview', 'Payment sent to review'],
    ['payment.resolved_manually', 'Matched a payment by hand'],
    ['something.new', 'something.new'],
  ])('labels %s as "%s"', (action, label) => {
    expect(render().describe(action)).toBe(label);
  });

  it('filters by person and action, trimming input', () => {
    const c = render();
    c.actor = '  bob ';
    c.action = 'invoice.';

    c.search();

    expect(api.audit).toHaveBeenLastCalledWith({ actor: 'bob', action: 'invoice.' });
  });

  it('clears filters and reloads', () => {
    const c = render();
    c.actor = 'bob';
    c.clear();
    expect(c.actor).toBe('');
    expect(api.audit).toHaveBeenLastCalledWith({ actor: '', action: '' });
  });

  it('pages back in time from the oldest entry shown', () => {
    const page = Array.from({ length: 100 }, (_, i) => entry(i, 'invoice.created', `2026-10-20T10:${String(i % 60).padStart(2, '0')}:00Z`));
    api.audit.mockReturnValueOnce(of(page)).mockReturnValueOnce(of([entry(500, 'payment.recorded')]));
    const c = render();

    const more = el.querySelector('.more') as HTMLButtonElement;
    expect(more).not.toBeNull();
    more.click();

    expect(api.audit).toHaveBeenLastCalledWith({ actor: '', action: '', before: page[99].at });
    expect(c.entries()).toHaveLength(101);
  });

  it('only offers older activity when the page is full', () => {
    api.audit.mockReturnValue(of([entry(1, 'invoice.created')]));
    render();
    expect(el.querySelector('.more')).toBeNull();
  });

  it('shows an empty state and errors', () => {
    api.audit.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 403 })));
    render();
    expect(text(el.querySelector('[role=alert]'))).toContain('Ask an admin');
    expect(text(el.querySelector('.table-wrap .hint'))).toBe('No activity matches these filters.');
  });
});
