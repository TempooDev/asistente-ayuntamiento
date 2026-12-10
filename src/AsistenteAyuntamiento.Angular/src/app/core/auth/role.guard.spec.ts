import { TestBed } from '@angular/core/testing';
import { ActivatedRouteSnapshot, Router, RouterStateSnapshot, UrlTree } from '@angular/router';
import { Observable, firstValueFrom } from 'rxjs';
import { FakeAuthSession, TEST_USER, provideTestDependencies, TEST_CLAIMS } from '../../../testing/test-providers';
import { AuthSession } from './auth-session.service';
import { ROLES } from './roles';
import { roleGuard } from './role.guard';

describe('roleGuard', () => {
  let auth: FakeAuthSession;

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: provideTestDependencies() });
    auth = TestBed.inject(AuthSession) as unknown as FakeAuthSession;
  });

  async function run(roles: string[]): Promise<string | boolean> {
    const result = await firstValueFrom(
      TestBed.runInInjectionContext(() =>
        roleGuard({ data: { roles } } as unknown as ActivatedRouteSnapshot, {} as RouterStateSnapshot),
      ) as Observable<boolean | UrlTree>,
    );
    return result instanceof UrlTree ? TestBed.inject(Router).serializeUrl(result) : result;
  }

  it('allows users with the role, ignoring case', async () => {
    auth.user$.next({ ...TEST_USER, [TEST_CLAIMS.roles]: ['Admin-Plataforma'] });
    expect(await run([ROLES.PLATFORM_ADMIN])).toBe(true);
  });

  it('accepts a single role given as a string', async () => {
    auth.user$.next({ ...TEST_USER, [TEST_CLAIMS.roles]: 'admin-plataforma' });
    expect(await run([ROLES.PLATFORM_ADMIN])).toBe(true);
  });

  it('sends users without the role to the chat', async () => {
    auth.user$.next({ ...TEST_USER, [TEST_CLAIMS.roles]: [ROLES.FUNCIONARIO] });
    expect(await run([ROLES.PLATFORM_ADMIN])).toBe('/chat');
  });

  it('sends anonymous users to login', async () => {
    auth.user$.next(null);
    expect(await run([ROLES.PLATFORM_ADMIN])).toBe('/login');
  });

  it('allows any signed-in user when the route requires no role', async () => {
    expect(await run([])).toBe(true);
  });
});
