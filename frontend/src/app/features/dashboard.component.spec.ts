import { HttpErrorResponse } from '@angular/common/http';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { of, throwError } from 'rxjs';
import { ApiService } from '../core/api.service';
import { FakeApi, dashboard, fakeApi, payment, text } from '../testing/fakes';
import { DashboardComponent } from './dashboard.component';

describe('DashboardComponent', () => {
  let api: FakeApi;

  function render() {
    TestBed.configureTestingModule({
      imports: [DashboardComponent],
      providers: [provideRouter([]), { provide: ApiService, useValue: api }],
    });
    const fixture = TestBed.createComponent(DashboardComponent);
    fixture.detectChanges();
    return fixture;
  }

  beforeEach(() => (api = fakeApi()));

  it('leads with the outstanding amount and what was reconciled', () => {
    const el: HTMLElement = render().nativeElement;

    expect(text(el.querySelector('h1'))).toBe('$1,695.00 outstanding across 3 invoices');
    expect(text(el.querySelector('.headline .hint'))).toBe('$565.00 reconciled this month.');
  });

  it('shows the payment mix as a proportional strip with an accessible label', () => {
    api.payments.mockReturnValue(of([
      payment({ id: '1', status: 'Matched' }), payment({ id: '2', status: 'Matched' }),
      payment({ id: '3', status: 'NeedsReview' }), payment({ id: '4', status: 'Unmatched' }),
    ]));
    const el: HTMLElement = render().nativeElement;

    const strip = el.querySelector('.strip')!;
    expect(strip.getAttribute('aria-label')).toBe('2 matched, 1 need review, 1 waiting to match');
    expect((el.querySelector('.seg.matched') as HTMLElement).style.flexGrow).toBe('2');
    expect((el.querySelector('.seg.review') as HTMLElement).style.flexGrow).toBe('1');
    expect(Array.from(el.querySelectorAll('.legend dd')).map(text)).toEqual(['2', '1', '1']);
  });

  it('invites the user to record a payment when there are none', () => {
    const el: HTMLElement = render().nativeElement;

    expect(el.querySelector('.strip')).toBeNull();
    expect(text(el.querySelector('.strip-sheet .hint'))).toContain('Record a payment');
  });

  it('highlights overdue invoices and payments needing review', () => {
    const el: HTMLElement = render().nativeElement;
    const figures = el.querySelectorAll('.figure .big');

    expect(figures[0].classList).toContain('alert');
    expect(figures[1].classList).toContain('warn');
  });

  it('keeps figures neutral when nothing needs attention', () => {
    api.dashboard.mockReturnValue(of(dashboard({ overdueInvoices: 0, paymentsNeedingReview: 0 })));
    const el: HTMLElement = render().nativeElement;

    el.querySelectorAll('.figure .big').forEach(f => {
      expect(f.classList).not.toContain('alert');
      expect(f.classList).not.toContain('warn');
    });
  });

  it('explains when the API cannot be reached', () => {
    api.dashboard.mockReturnValue(throwError(() => new HttpErrorResponse({ status: 0 })));
    const el: HTMLElement = render().nativeElement;

    expect(text(el.querySelector('[role=alert]'))).toContain('API is unreachable');
    expect(el.querySelector('h1')).toBeNull();
  });
});
