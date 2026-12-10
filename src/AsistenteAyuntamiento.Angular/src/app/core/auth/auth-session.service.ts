import { Injectable, InjectionToken, inject } from '@angular/core';
import { DOCUMENT } from '@angular/common';
import { Router } from '@angular/router';
import { BehaviorSubject, Observable, distinctUntilChanged, map } from 'rxjs';
import { User, UserManager, UserManagerSettings, UserProfile, WebStorageStateStore } from 'oidc-client-ts';
import { AUTH_ERROR_CODES } from './auth-error-codes';
import { AUTH_RUNTIME_CONFIG } from './auth-runtime-config';

/** Creates the OpenID Connect client; replaced in tests. */
export const USER_MANAGER_FACTORY = new InjectionToken<(settings: UserManagerSettings) => UserManager>('USER_MANAGER_FACTORY', {
  providedIn: 'root',
  factory: () => settings => new UserManager(settings),
});

export interface LoginRequest {
  /** Organization to sign in to (Auth0 Organizations); providers that do not know the parameter ignore it. */
  organization?: string;
  invitation?: string;
  /** Route to return to after login. */
  returnTo?: string;
  /** 'none' for a silent organization switch, 'login' to force the credentials screen. */
  prompt?: 'none' | 'login';
}

/**
 * The browser side of an OpenID Connect session (authorization code with PKCE) for any provider: Keycloak, Auth0, Entra
 * ID, a municipality's own. It wraps oidc-client-ts and exposes the state the app needs; roles, tenant and the rest of
 * the policy live in AuthFacade and the guards.
 */
@Injectable({ providedIn: 'root' })
export class AuthSession {
  private readonly config = inject(AUTH_RUNTIME_CONFIG);
  private readonly createManager = inject(USER_MANAGER_FACTORY);
  private readonly document = inject(DOCUMENT);
  private readonly router = inject(Router);

  private manager: UserManager | null = null;
  private readonly userState = new BehaviorSubject<User | null>(null);
  private readonly loadingState = new BehaviorSubject(true);
  private readonly errorState = new BehaviorSubject<Error | null>(null);

  readonly isLoading$: Observable<boolean> = this.loadingState.asObservable();
  readonly isAuthenticated$: Observable<boolean> = this.userState.pipe(
    map(user => user !== null),
    distinctUntilChanged(),
  );
  /** Claims of the ID token. */
  readonly user$: Observable<UserProfile | null> = this.userState.pipe(map(user => user?.profile ?? null));
  readonly idTokenClaims$: Observable<UserProfile | null> = this.user$;
  readonly error$: Observable<Error | null> = this.errorState.asObservable();

  /** Opens the session: reads the stored user and renews it if it expired. Safe to call without a loaded configuration. */
  async initialize(): Promise<void> {
    if (!this.config.loaded) {
      this.loadingState.next(false);
      return;
    }

    const origin = this.document.location.origin;
    const manager = this.createManager({
      authority: this.config.authority,
      client_id: this.config.clientId,
      redirect_uri: `${origin}/callback`,
      post_logout_redirect_uri: origin,
      response_type: 'code',
      scope: this.config.scope,
      // Shared between tabs, like the previous SDK configuration.
      userStore: new WebStorageStateStore({ store: localStorage }),
      loadUserInfo: false,
      // Renews with the refresh token before the access token expires.
      automaticSilentRenew: true,
    });
    this.manager = manager;

    manager.events.addUserLoaded(user => this.userState.next(user));
    manager.events.addUserUnloaded(() => this.userState.next(null));
    // A renewal that fails (revoked refresh token, session closed at the provider) ends the session here.
    manager.events.addSilentRenewError(() => void manager.removeUser());

    try {
      let user = await manager.getUser();
      if (user?.expired) {
        try {
          user = await manager.signinSilent();
        } catch {
          await manager.removeUser();
          user = null;
        }
      }
      this.userState.next(user);
    } catch (err) {
      this.errorState.next(asError(err));
    } finally {
      this.loadingState.next(false);
    }
  }

  /** Redirects to the provider's login page. */
  async login(request: LoginRequest = {}): Promise<void> {
    const extraQueryParams: Record<string, string> = {};
    if (this.config.audience) extraQueryParams['audience'] = this.config.audience;
    if (request.organization) extraQueryParams['organization'] = request.organization;
    if (request.invitation) extraQueryParams['invitation'] = request.invitation;

    try {
      await this.requireManager().signinRedirect({
        state: request.returnTo ? { target: request.returnTo } : undefined,
        prompt: request.prompt,
        extraQueryParams,
      });
    } catch (err) {
      this.fail(err);
    }
  }

  /** Completes the login on the callback route; returns the route to go to. */
  async completeLogin(): Promise<string> {
    try {
      const user = await this.requireManager().signinRedirectCallback();
      this.userState.next(user);
      const target = (user.state as { target?: unknown } | undefined)?.target;
      // Only an in-app path: the state travels through the provider and the address bar.
      return typeof target === 'string' && target.startsWith('/') && !target.startsWith('//') ? target : '/chat';
    } catch (err) {
      this.errorState.next(asError(err));
      throw err;
    }
  }

  /** Ends the session here and at the provider, then returns to `returnTo`. */
  async logout(returnTo: string = this.document.location.origin): Promise<void> {
    const manager = this.manager;
    if (!manager) {
      this.navigateTo(returnTo);
      return;
    }
    try {
      await manager.signoutRedirect({ post_logout_redirect_uri: returnTo });
    } catch {
      // A provider without an end-session endpoint: the local session is closed and the user goes back to the app.
      await manager.removeUser();
      this.navigateTo(returnTo);
    }
  }

  /** A valid access token, renewed first if it expired; null when there is no session. */
  async getAccessToken(): Promise<string | null> {
    const manager = this.manager;
    if (!manager) return null;
    let user = await manager.getUser();
    if (user?.expired) {
      try {
        user = await manager.signinSilent();
      } catch {
        await manager.removeUser();
        return null;
      }
    }
    return user?.access_token ?? null;
  }

  private navigateTo(url: string): void {
    this.document.location.assign(url);
  }

  private requireManager(): UserManager {
    if (!this.manager) throw new Error('The identity provider configuration is not loaded.');
    return this.manager;
  }

  private fail(err: unknown): void {
    console.error('Sign-in failed', err);
    this.errorState.next(asError(err));
    void this.router.navigate(['/error'], { queryParams: { code: AUTH_ERROR_CODES.loginFailed } });
  }
}

function asError(err: unknown): Error {
  return err instanceof Error ? err : new Error(String(err));
}
