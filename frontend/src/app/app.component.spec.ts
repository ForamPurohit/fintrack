import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { AuthService } from './core/auth.service';
import { FakeAuth, text } from './testing/fakes';

describe('AppComponent', () => {
  function render(auth: FakeAuth) {
    TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter([]), { provide: AuthService, useValue: auth }],
    });
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  const links = (el: HTMLElement) => Array.from(el.querySelectorAll('nav a')).map(text);

  it('shows the Activity page to admins', () => {
    expect(links(render(FakeAuth.admin()))).toEqual(['Overview', 'Invoices', 'Payments', 'Activity']);
  });

  it('hides the Activity page from everyone else', () => {
    expect(links(render(FakeAuth.accountant()))).toEqual(['Overview', 'Invoices', 'Payments']);
  });

  it('shows who is signed in and signs out', () => {
    const auth = FakeAuth.accountant();
    const el = render(auth);

    expect(text(el.querySelector('.who span'))).toBe('bob');
    (el.querySelector('.who button') as HTMLButtonElement).click();
    expect(auth.logout).toHaveBeenCalled();
  });
});
