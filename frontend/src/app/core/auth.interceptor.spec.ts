import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { FakeAuth } from '../testing/fakes';
import { authInterceptor } from './auth.interceptor';
import { AuthService } from './auth.service';

describe('authInterceptor', () => {
  let http: HttpClient;
  let backend: HttpTestingController;
  let auth: FakeAuth;

  beforeEach(() => {
    auth = new FakeAuth();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: AuthService, useValue: auth },
      ],
    });
    http = TestBed.inject(HttpClient);
    backend = TestBed.inject(HttpTestingController);
  });

  afterEach(() => backend.verify());

  it('adds a bearer token to API calls', async () => {
    http.get('http://localhost:5000/api/invoices').subscribe();
    await Promise.resolve();   // token() is async

    const req = backend.expectOne('http://localhost:5000/api/invoices');
    expect(req.request.headers.get('Authorization')).toBe('Bearer test-token');
    req.flush([]);
  });

  it('leaves other hosts alone so the token never leaks', () => {
    http.get('https://fonts.googleapis.com/css2').subscribe();

    const req = backend.expectOne('https://fonts.googleapis.com/css2');
    expect(req.request.headers.has('Authorization')).toBe(false);
    expect(auth.token).not.toHaveBeenCalled();
    req.flush('');
  });
});
