import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { UserManager, UserManagerSettings } from 'oidc-client-ts';
import { firstValueFrom } from 'rxjs';
import { TEST_AUTH_CONFIG } from '../../../testing/test-providers';
import { AUTH_RUNTIME_CONFIG } from './auth-runtime-config';
import { AuthSession, USER_MANAGER_FACTORY } from './auth-session.service';

interface StoredUser {
  access_token: string;
  expired: boolean;
  profile: Record<string, unknown>;
  state?: unknown;
}

/** Just enough of oidc-client-ts' UserManager for the session. */
class FakeUserManager {
  user: StoredUser | null = null;
  renewed: StoredUser | null = null;
  readonly handlers: Record<string, (...args: unknown[]) => void> = {};
  readonly events = {
    addUserLoaded: (cb: (...args: unknown[]) => void) => (this.handlers['loaded'] = cb),
    addUserUnloaded: (cb: (...args: unknown[]) => void) => (this.handlers['unloaded'] = cb),
    addSilentRenewError: (cb: (...args: unknown[]) => void) => (this.handlers['renewError'] = cb),
  };
  readonly removeUser = vi.fn(async () => {
    this.user = null;
  });
  readonly getUser = vi.fn(async () => this.user);
  readonly signinSilent = vi.fn(async () => {
    if (!this.renewed) throw new Error('refresh token revoked');
    this.user = this.renewed;
    return this.renewed;
  });
  readonly signinRedirect = vi.fn(async (..._args: unknown[]) => undefined);
  readonly signinRedirectCallback = vi.fn(async () => this.user as StoredUser);
  readonly signoutRedirect = vi.fn(async (..._args: unknown[]) => undefined);
}

describe('AuthSession', () => {
  let manager: FakeUserManager;
  let settings: UserManagerSettings | undefined;
  let created: number;

  function setup(config = TEST_AUTH_CONFIG) {
    manager = new FakeUserManager();
    settings = undefined;
    created = 0;
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        { provide: AUTH_RUNTIME_CONFIG, useValue: config },
        {
          provide: USER_MANAGER_FACTORY,
          useValue: (s: UserManagerSettings) => {
            settings = s;
            created++;
            return manager as unknown as UserManager;
          },
        },
      ],
    });
    return TestBed.inject(AuthSession);
  }

  const storedUser = (overrides: Partial<StoredUser> = {}): StoredUser => ({
    access_token: 'access-1',
    expired: false,
    profile: { sub: 'u1', org_id: 'org_A' },
    ...overrides,
  });

  it('creates no client and finishes loading when the configuration is missing', async () => {
    const session = setup({ ...TEST_AUTH_CONFIG, loaded: false });

    await session.initialize();

    expect(created).toBe(0);
    expect(await firstValueFrom(session.isLoading$)).toBe(false);
    expect(await firstValueFrom(session.isAuthenticated$)).toBe(false);
    expect(await session.getAccessToken()).toBeNull();
  });

  it('configures the client from the runtime settings', async () => {
    const session = setup();

    await session.initialize();

    expect(settings).toMatchObject({
      authority: 'https://test.auth0.com/',
      client_id: 'client',
      redirect_uri: `${window.location.origin}/callback`,
      response_type: 'code',
      scope: 'openid profile email',
      automaticSilentRenew: true,
    });
  });

  it('restores the stored user and exposes its claims', async () => {
    const session = setup();
    manager.user = storedUser();

    await session.initialize();

    expect(await firstValueFrom(session.isAuthenticated$)).toBe(true);
    expect(await firstValueFrom(session.user$)).toEqual({ sub: 'u1', org_id: 'org_A' });
    expect(await firstValueFrom(session.isLoading$)).toBe(false);
  });

  it('renews an expired stored user, and drops it when the renewal fails', async () => {
    const renewing = setup();
    manager.user = storedUser({ expired: true });
    manager.renewed = storedUser({ access_token: 'access-2' });
    await renewing.initialize();
    expect(await renewing.getAccessToken()).toBe('access-2');

    TestBed.resetTestingModule();
    const failing = setup();
    manager.user = storedUser({ expired: true });
    await failing.initialize();
    expect(await firstValueFrom(failing.isAuthenticated$)).toBe(false);
    expect(manager.removeUser).toHaveBeenCalled();
  });

  it('ends the session when a background renewal fails', async () => {
    const session = setup();
    manager.user = storedUser();
    await session.initialize();

    manager.handlers['renewError']();
    manager.handlers['unloaded']();

    expect(manager.removeUser).toHaveBeenCalled();
    expect(await firstValueFrom(session.isAuthenticated$)).toBe(false);
  });

  it('sends the audience, organization, invitation, prompt and return route to the provider', async () => {
    const session = setup();
    await session.initialize();

    await session.login({ organization: 'org_X', invitation: 'inv_1', prompt: 'none', returnTo: '/documentos' });

    expect(manager.signinRedirect).toHaveBeenCalledWith({
      state: { target: '/documentos' },
      prompt: 'none',
      extraQueryParams: { audience: 'api', organization: 'org_X', invitation: 'inv_1' },
    });
  });

  it('sends only the audience on a plain login', async () => {
    const session = setup();
    await session.initialize();

    await session.login();

    expect(manager.signinRedirect).toHaveBeenCalledWith({ state: undefined, prompt: undefined, extraQueryParams: { audience: 'api' } });
  });

  it('completes the login and returns the route the user asked for', async () => {
    const session = setup();
    await session.initialize();
    manager.user = storedUser({ state: { target: '/documentos' } });

    expect(await session.completeLogin()).toBe('/documentos');
    expect(await firstValueFrom(session.isAuthenticated$)).toBe(true);
  });

  it.each(['//evil.example/phish', 'https://evil.example', undefined, 42])('ignores a return target that is not an in-app path (%s)', async target => {
    const session = setup();
    await session.initialize();
    manager.user = storedUser({ state: { target } });

    expect(await session.completeLogin()).toBe('/chat');
  });

  it('keeps the error when the callback fails', async () => {
    const session = setup();
    await session.initialize();
    manager.signinRedirectCallback.mockRejectedValueOnce(new Error('invalid state'));

    await expect(session.completeLogin()).rejects.toThrow('invalid state');
    expect((await firstValueFrom(session.error$))?.message).toBe('invalid state');
  });

  it('signs out at the provider and falls back to a local sign-out without an end-session endpoint', async () => {
    const session = setup();
    await session.initialize();

    await session.logout('https://app.example');
    expect(manager.signoutRedirect).toHaveBeenCalledWith({ post_logout_redirect_uri: 'https://app.example' });

    manager.signoutRedirect.mockRejectedValueOnce(new Error('no end_session_endpoint'));
    const navigateTo = vi.spyOn(session as unknown as { navigateTo(url: string): void }, 'navigateTo').mockImplementation(() => undefined);
    await session.logout('https://app.example');

    expect(manager.removeUser).toHaveBeenCalled();
    expect(navigateTo).toHaveBeenCalledWith('https://app.example');
  });
});
