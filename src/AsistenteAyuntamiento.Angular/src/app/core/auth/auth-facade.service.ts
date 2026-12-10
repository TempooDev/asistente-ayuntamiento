import { Injectable, computed, inject } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { HttpBackend, HttpClient } from '@angular/common/http';
import { toSignal } from '@angular/core/rxjs-interop';
import { Observable, map } from 'rxjs';
import { HubConnectionFactory } from '../realtime/hub-connection.factory';
import { AUTH_RUNTIME_CONFIG } from './auth-runtime-config';
import { AuthSession, LoginRequest } from './auth-session.service';
import { rolesFromClaims } from './auth-claims';
import { ORGANIZATION_ADMIN_ROLES, PLATFORM_ADMIN_ROLES } from './roles';

const LAST_ORGANIZATION_KEY = 'last_org_id';

export type LoginOptions = LoginRequest;

/** Auth0 tenants (the only provider with a password-reset API this app knows), including their regional domains. */
const AUTH0_HOST = /\.auth0\.com$/i;

/** Single entry point for the signed-in user: state, roles, organization, login and logout. */
@Injectable({ providedIn: 'root' })
export class AuthFacade {
  private readonly session = inject(AuthSession);
  private readonly document = inject(DOCUMENT);
  private readonly hubs = inject(HubConnectionFactory);
  private readonly runtimeConfig = inject(AUTH_RUNTIME_CONFIG);
  /** Without interceptors: the provider's endpoints must not receive the API token. */
  private readonly plainHttp = new HttpClient(inject(HttpBackend));

  readonly isLoading = toSignal(this.session.isLoading$, { initialValue: true });
  readonly isAuthenticated = toSignal(this.session.isAuthenticated$, { initialValue: false });
  readonly user = toSignal(this.session.user$, { initialValue: null });
  readonly roles = computed(() => rolesFromClaims(this.user(), this.runtimeConfig.rolesClaim));
  /** Manages the shared knowledge base (documents, scraper, Arena analytics). */
  readonly isPlatformAdmin = computed(() => this.hasAnyRole(PLATFORM_ADMIN_ROLES));
  /** Manages the organization (AI settings, usage metrics, Arena comparison). */
  readonly isOrganizationAdmin = computed(() => this.hasAnyRole(ORGANIZATION_ADMIN_ROLES));
  readonly isAdmin = computed(() => this.isPlatformAdmin() || this.isOrganizationAdmin());
  readonly orgId = computed(() => (this.user()?.[this.runtimeConfig.tenantClaim] as string | undefined) ?? this.lastOrganization());
  /** The password can be reset from the app only with Auth0; other providers offer it on their own login page. */
  get canResetPassword(): boolean {
    return AUTH0_HOST.test(this.authorityHost());
  }

  /** Whether the user has at least one of roles (case-insensitive). No roles required means true. */
  hasAnyRole(roles: readonly string[], userRoles = this.roles()): boolean {
    return roles.length === 0 || roles.some(role => userRoles.includes(role.toLowerCase()));
  }

  loginWithOrg(options: LoginOptions = {}): void {
    const organization = options.organization ?? this.lastOrganization() ?? undefined;
    if (options.organization) {
      this.rememberOrganization(options.organization);
    }
    void this.session.login({ ...options, organization });
  }

  /** Closes the SignalR connections first so no hub keeps running with the old session. */
  async logout(): Promise<void> {
    await this.hubs.stopAll();
    await this.session.logout(this.document.location.origin);
  }

  rememberOrganization(organization: string): void {
    try {
      localStorage.setItem(LAST_ORGANIZATION_KEY, organization);
    } catch {
      // Storage unavailable (private mode): the organization is simply not remembered.
    }
  }

  lastOrganization(): string | null {
    try {
      return localStorage.getItem(LAST_ORGANIZATION_KEY);
    } catch {
      return null;
    }
  }

  /** Asks Auth0 to email a password-reset link (database connections only; social logins have no password). */
  requestPasswordReset(email: string): Observable<void> {
    return this.plainHttp
      .post(
        `${this.runtimeConfig.authority.replace(/\/+$/, '')}/dbconnections/change_password`,
        { client_id: this.runtimeConfig.clientId, email, connection: 'Username-Password-Authentication' },
        { responseType: 'text' },
      )
      .pipe(map(() => undefined));
  }

  private authorityHost(): string {
    try {
      return new URL(this.runtimeConfig.authority).hostname;
    } catch {
      return '';
    }
  }
}
