import { inject } from '@angular/core';
import { CanActivateFn, Router } from '@angular/router';
import { map, take } from 'rxjs';
import { AuthFacade } from './auth-facade.service';
import { AuthSession } from './auth-session.service';
import { AUTH_RUNTIME_CONFIG } from './auth-runtime-config';
import { rolesFromClaims } from './auth-claims';

/**
 * Requires one of route.data.roles. Only improves the UX: the API authorizes every admin call itself.
 * Users without the role go to the chat; anonymous users to the login page.
 */
export const roleGuard: CanActivateFn = route => {
  const session = inject(AuthSession);
  const config = inject(AUTH_RUNTIME_CONFIG);
  const facade = inject(AuthFacade);
  const router = inject(Router);
  const required: string[] = route.data['roles'] ?? [];

  return session.user$.pipe(
    take(1),
    map(user => {
      if (!user) return router.createUrlTree(['/login']);
      return facade.hasAnyRole(required, rolesFromClaims(user, config.rolesClaim)) ? true : router.createUrlTree(['/chat']);
    }),
  );
};
