import { TestBed } from '@angular/core/testing';
import { AuthService } from './auth.service';

const kc = {
  init: jest.fn().mockResolvedValue(true),
  updateToken: jest.fn().mockResolvedValue(true),
  logout: jest.fn(),
  token: 'jwt-123' as string | undefined,
  tokenParsed: undefined as Record<string, unknown> | undefined,
};
const ctor = jest.fn();
jest.mock('keycloak-js', () => ({
  __esModule: true,
  default: jest.fn().mockImplementation((config: unknown) => { ctor(config); return kc; }),
}));

describe('AuthService', () => {
  let auth: AuthService;

  beforeEach(() => {
    jest.clearAllMocks();
    kc.token = 'jwt-123';
    kc.tokenParsed = { preferred_username: 'alice', roles: ['fintrack-admin'] };
    auth = TestBed.inject(AuthService);
  });

  it('configures Keycloak from the environment', () => {
    expect(ctor).toHaveBeenCalledWith({ url: 'http://localhost:8080', realm: 'fintrack', clientId: 'fintrack-web' });
  });

  it('forces login with PKCE on start-up', async () => {
    await auth.init();
    expect(kc.init).toHaveBeenCalledWith({ onLoad: 'login-required', pkceMethod: 'S256', checkLoginIframe: false });
  });

  it('refreshes the token when it expires within 30 seconds', async () => {
    await expect(auth.token()).resolves.toBe('jwt-123');
    expect(kc.updateToken).toHaveBeenCalledWith(30);
  });

  it('returns an empty token rather than undefined', async () => {
    kc.token = undefined;
    await expect(auth.token()).resolves.toBe('');
  });

  it('reads the username from the token', () => {
    expect(auth.username).toBe('alice');
    kc.tokenParsed = undefined;
    expect(auth.username).toBe('');
  });

  it.each([
    [['fintrack-admin'], true, true],
    [['fintrack-accountant'], true, false],
    [['fintrack-viewer'], false, false],
    [[], false, false],
  ])('roles %j give canWrite=%s canApprove=%s', (roles, canWrite, canApprove) => {
    kc.tokenParsed = { roles };
    expect(auth.canWrite).toBe(canWrite);
    expect(auth.canApprove).toBe(canApprove);
  });

  it('hasRole matches any of the given roles', () => {
    kc.tokenParsed = { roles: ['fintrack-viewer'] };
    expect(auth.hasRole('fintrack-admin', 'fintrack-viewer')).toBe(true);
    expect(auth.hasRole('fintrack-admin')).toBe(false);
  });

  it('logs out back to the app', () => {
    auth.logout();
    expect(kc.logout).toHaveBeenCalledWith({ redirectUri: window.location.origin });
  });
});
