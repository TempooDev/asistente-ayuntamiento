import { HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { from, switchMap } from 'rxjs';
import { environment } from '../../../environments/environment';
import { AuthSession } from './auth-session.service';

const API_PATHS = ['/api/', '/hubs/'];

/** Whether a request goes to this app's API: only those get the access token, never a third party. */
export function isApiRequest(url: string, apiBaseUrl: string = environment.apiBaseUrl): boolean {
  return API_PATHS.some(path => url.startsWith(path) || (apiBaseUrl !== '' && url.startsWith(`${apiBaseUrl}${path}`)));
}

/** Adds the bearer token to the calls to the API. */
export const authInterceptor: HttpInterceptorFn = (req, next) => {
  if (!isApiRequest(req.url)) return next(req);
  return from(inject(AuthSession).getAccessToken()).pipe(
    switchMap(token => next(token ? req.clone({ setHeaders: { Authorization: `Bearer ${token}` } }) : req)),
  );
};
