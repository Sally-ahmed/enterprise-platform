import { HttpClient } from '@angular/common/http';
import { Directive, Injectable, TemplateRef, ViewContainerRef, computed, effect, inject, input, signal } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { CacheLookupPolicy, InteractionRequiredAuthError, PublicClientApplication } from '@azure/msal-browser';
import { firstValueFrom } from 'rxjs';

/** Served by the portal API at /config.json. */
export interface RuntimeConfig {
  authMode: 'dev' | 'entra';
  clientId?: string;
  authority?: string;
  portalScope?: string;
  platformScope?: string;
  languages: ('en' | 'ar')[];
  layout?: 'top' | 'side';
}

/** A made-up person for local development. */
export interface DevUser {
  id: string;
  name: string;
  email?: string;
  roles: string[];
}

export interface Me {
  id: string;
  name: string;
  email?: string;
  roles: string[];
}

const DEV_KEY = 'pk-dev-user';

/** Sign-in through Entra ID, or a user switcher in development. Tokens stay in session storage. */
@Injectable({ providedIn: 'root' })
export class AuthService {
  private readonly http = inject(HttpClient);
  private msal?: PublicClientApplication;
  private config!: RuntimeConfig;

  readonly me = signal<Me | null>(null);
  readonly devUsers = signal<DevUser[]>([]);
  readonly isDev = computed(() => this.devUsers().length > 0);

  async start(config: RuntimeConfig, devUsers: DevUser[]): Promise<void> {
    this.config = config;
    if (config.authMode === 'dev') {
      this.devUsers.set(devUsers);
    } else {
      this.msal = new PublicClientApplication({
        auth: { clientId: config.clientId!, authority: config.authority!, redirectUri: location.origin + '/' },
      });
      await this.msal.initialize();
      const result = await this.msal.handleRedirectPromise();
      const account = result?.account ?? this.msal.getAllAccounts()[0];
      if (!account) {
        await this.msal.loginRedirect({ scopes: [config.portalScope!] });
        return;
      }
      this.msal.setActiveAccount(account);
    }
    this.me.set(await firstValueFrom(this.http.get<Me>('/api/me')));
  }

  hasRole(...roles: string[]): boolean {
    return roles.length === 0 || roles.some((r) => this.me()?.roles.includes(r));
  }

  /** Authorization header value for one of our own URLs, or null for anything else. */
  async headerFor(url: string): Promise<string | null> {
    const platform = url.startsWith('/platform/');
    if (!platform && !url.startsWith('/api/')) return null;
    if (this.config.authMode === 'dev') return 'Dev ' + encodeDev(this.currentDevUser());

    const request = { scopes: [platform ? this.config.platformScope! : this.config.portalScope!] };
    try {
      const r = await this.msal!.acquireTokenSilent({ ...request, cacheLookupPolicy: CacheLookupPolicy.AccessTokenAndRefreshToken });
      return `Bearer ${r.accessToken}`;
    } catch (e) {
      if (!(e instanceof InteractionRequiredAuthError)) throw e;
      await this.msal!.acquireTokenRedirect(request);
      return null;
    }
  }

  signOut(): void {
    void this.msal?.logoutRedirect();
  }

  switchDevUser(id: string): void {
    sessionStorage.setItem(DEV_KEY, id);
    location.assign('/');
  }

  private currentDevUser(): DevUser {
    const id = sessionStorage.getItem(DEV_KEY);
    return this.devUsers().find((u) => u.id === id) ?? this.devUsers()[0];
  }
}

function encodeDev(user: DevUser): string {
  const bytes = new TextEncoder().encode(JSON.stringify({ ...user, isApp: false }));
  return btoa(String.fromCodePoint(...bytes));
}

/** canActivate: [requireRole('Portal.Reader')]. The API enforces access; this only avoids showing an empty page. */
export function requireRole(...roles: string[]): CanActivateFn {
  return () => inject(AuthService).hasRole(...roles) || inject(Router).createUrlTree(['/not-allowed']);
}

/** <button *pkHasRole="'Portal.Admin'">. Hides content the user has no role for. */
@Directive({ selector: '[pkHasRole]' })
export class HasRoleDirective {
  readonly pkHasRole = input.required<string | string[]>();

  constructor() {
    const auth = inject(AuthService);
    const template = inject(TemplateRef);
    const container = inject(ViewContainerRef);
    effect(() => {
      container.clear();
      if (auth.hasRole(...[this.pkHasRole()].flat())) container.createEmbeddedView(template);
    });
  }
}
