import { EnvironmentProviders, Provider } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { provideHttpClientTesting } from '@angular/common/http/testing';
import { provideRouter } from '@angular/router';
import { BehaviorSubject, of } from 'rxjs';
import { HubConnectionFactory } from '../app/core/realtime/hub-connection.factory';
import { AUTH_RUNTIME_CONFIG, AuthRuntimeConfig } from '../app/core/auth/auth-runtime-config';
import { AuthSession, LoginRequest } from '../app/core/auth/auth-session.service';

export const TEST_USER = {
  sub: 'test-user',
  name: 'Test User',
  email: 'test@example.com',
};

/** Claim names the test configuration uses (AUTH_RUNTIME_CONFIG below). */
export const TEST_CLAIMS = {
  tenant: 'org_id',
  roles: 'https://test.asistente/roles',
  organizations: 'https://test.asistente/orgs',
} as const;

/** Identity provider settings of the specs: an Auth0-style tenant, as the API serves them. */
export const TEST_AUTH_CONFIG: AuthRuntimeConfig = {
  authority: 'https://test.auth0.com/',
  clientId: 'client',
  audience: 'api',
  tenantClaim: TEST_CLAIMS.tenant,
  rolesClaim: TEST_CLAIMS.roles,
  organizationsClaim: TEST_CLAIMS.organizations,
  scope: 'openid profile email',
  loaded: true,
};

/** `AuthSession` double: an authenticated user and no-op redirects. */
export class FakeAuthSession {
  readonly isLoading$ = of(false);
  readonly isAuthenticated$ = new BehaviorSubject(true);
  readonly user$ = new BehaviorSubject<Record<string, unknown> | null>(TEST_USER);
  readonly idTokenClaims$ = new BehaviorSubject<Record<string, unknown> | null>({ org_id: 'org_test' });
  readonly error$ = new BehaviorSubject<Error | null>(null);
  readonly loginCalls: LoginRequest[] = [];
  readonly logoutCalls: (string | undefined)[] = [];
  getAccessToken() {
    return Promise.resolve('test-token');
  }
  login(request: LoginRequest = {}) {
    this.loginCalls.push(request);
    return Promise.resolve();
  }
  logout(returnTo?: string) {
    this.logoutCalls.push(returnTo);
    return Promise.resolve();
  }
  completeLogin() {
    return Promise.resolve('/chat');
  }
}

/** SignalR connection double: handlers are recorded, nothing touches the network. */
export class FakeHubConnection {
  readonly handlers = new Map<string, (...args: unknown[]) => void>();
  on(event: string, handler: (...args: unknown[]) => void) {
    this.handlers.set(event, handler);
  }
  off(event: string) {
    this.handlers.delete(event);
  }
  invoke() {
    return Promise.resolve(undefined);
  }
  send() {
    return Promise.resolve();
  }
  stream() {
    return { subscribe: () => ({ dispose: () => undefined }) };
  }
  start() {
    return Promise.resolve();
  }
  stop() {
    return Promise.resolve();
  }
  onclose() {}
  onreconnecting() {}
  onreconnected() {}
}

/** `HubConnectionFactory` double that hands out fake, always-connected hubs. */
export class FakeHubConnectionFactory {
  readonly connections = new Map<string, FakeHubConnection>();
  get(path: string, configure?: (connection: never) => void) {
    let connection = this.connections.get(path);
    if (!connection) {
      connection = new FakeHubConnection();
      configure?.(connection as never);
      this.connections.set(path, connection);
    }
    return { connection, isConnected: true, ensureConnected: () => Promise.resolve() };
  }
  stopAll() {
    return Promise.resolve();
  }
}

/** Common providers for component and service specs (auth session, HttpClient testing backend, router, SignalR). */
export function provideTestDependencies(): (Provider | EnvironmentProviders)[] {
  return [
    provideHttpClient(),
    provideHttpClientTesting(),
    provideRouter([]),
    { provide: AuthSession, useClass: FakeAuthSession },
    { provide: HubConnectionFactory, useClass: FakeHubConnectionFactory },
    { provide: AUTH_RUNTIME_CONFIG, useValue: TEST_AUTH_CONFIG },
  ];
}
