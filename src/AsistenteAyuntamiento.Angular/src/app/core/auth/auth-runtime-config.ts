import { InjectionToken } from '@angular/core';

/** Identity provider settings served by the API at /api/config/oidc (they differ per deployment). */
export interface AuthRuntimeConfig {
  /** Issuer URL; the OpenID Connect discovery document is read from it. */
  authority: string;
  clientId: string;
  audience: string;
  /** Claim with the tenant (the municipality or public body). */
  tenantClaim: string;
  /** Top-level claim with the roles. */
  rolesClaim: string;
  /** Claim that lists the user's organizations; only some providers (Auth0) sign a user in without one. */
  organizationsClaim: string;
  scope: string;
  /** False until the settings were loaded; the auth guard sends the user to /error if loading failed. */
  loaded: boolean;
}

export const AUTH_RUNTIME_CONFIG = new InjectionToken<AuthRuntimeConfig>('AUTH_RUNTIME_CONFIG', {
  providedIn: 'root',
  factory: () => ({
    authority: '',
    clientId: '',
    audience: '',
    tenantClaim: 'org_id',
    rolesClaim: 'roles',
    organizationsClaim: '',
    scope: 'openid profile email',
    loaded: false,
  }),
});
