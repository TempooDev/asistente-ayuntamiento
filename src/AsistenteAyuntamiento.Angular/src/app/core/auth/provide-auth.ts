import { EnvironmentProviders, inject, provideAppInitializer } from '@angular/core';
import { HttpBackend, HttpClient } from '@angular/common/http';
import { firstValueFrom } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AUTH_RUNTIME_CONFIG, AuthRuntimeConfig } from './auth-runtime-config';
import { AuthSession } from './auth-session.service';

/**
 * Loads the identity provider settings before the app starts and opens the session (reads the stored user). HttpBackend
 * bypasses the interceptors (the auth interceptor needs this very configuration). If loading fails the app still starts
 * and the guard shows the error page.
 */
export function provideAuthRuntimeConfig(): EnvironmentProviders {
  return provideAppInitializer(async () => {
    const runtime = inject(AUTH_RUNTIME_CONFIG);
    const session = inject(AuthSession);
    const http = new HttpClient(inject(HttpBackend));

    try {
      const loaded = await firstValueFrom(http.get<Partial<AuthRuntimeConfig>>(`${environment.apiBaseUrl}/api/config/oidc`));
      runtime.authority = loaded.authority ?? '';
      runtime.clientId = loaded.clientId ?? '';
      runtime.audience = loaded.audience ?? '';
      runtime.tenantClaim = loaded.tenantClaim || runtime.tenantClaim;
      runtime.rolesClaim = loaded.rolesClaim || runtime.rolesClaim;
      runtime.organizationsClaim = loaded.organizationsClaim ?? '';
      runtime.scope = loaded.scope || runtime.scope;
      runtime.loaded = !!runtime.authority && !!runtime.clientId;
    } catch (err) {
      console.error('Failed to load the identity provider configuration', err);
    }

    await session.initialize();
  });
}
