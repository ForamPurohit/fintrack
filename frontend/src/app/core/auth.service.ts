import { Injectable } from '@angular/core';
import Keycloak from 'keycloak-js';
import { environment } from '../../environments/environment';

@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly kc = new Keycloak(environment.keycloak);

  async init(): Promise<void> {
    await this.kc.init({ onLoad: 'login-required', pkceMethod: 'S256', checkLoginIframe: false });
  }

  /** Returns a token that is valid for at least 30 more seconds. */
  async token(): Promise<string> {
    await this.kc.updateToken(30);
    return this.kc.token ?? '';
  }

  get username(): string {
    return (this.kc.tokenParsed?.['preferred_username'] as string | undefined) ?? '';
  }

  hasRole(...roles: string[]): boolean {
    const granted = (this.kc.tokenParsed?.['roles'] as string[] | undefined) ?? [];
    return roles.some(r => granted.includes(r));
  }

  get canWrite(): boolean { return this.hasRole('fintrack-admin', 'fintrack-accountant'); }
  get canApprove(): boolean { return this.hasRole('fintrack-admin'); }

  logout(): void {
    this.kc.logout({ redirectUri: window.location.origin });
  }
}
