import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { FakeAuthSession } from '../../../testing/test-providers';
import { AuthSession } from './auth-session.service';
import { authInterceptor, isApiRequest } from './auth.interceptor';

describe('authInterceptor', () => {
  let http: HttpClient;
  let controller: HttpTestingController;
  let session: FakeAuthSession;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        { provide: AuthSession, useClass: FakeAuthSession },
      ],
    });
    http = TestBed.inject(HttpClient);
    controller = TestBed.inject(HttpTestingController);
    session = TestBed.inject(AuthSession) as unknown as FakeAuthSession;
  });

  it('sends the bearer token on /api and /hubs calls only', async () => {
    http.get('/api/users/me').subscribe();
    const request = await vi.waitFor(() => {
      const [req] = controller.match('/api/users/me');
      expect(req).toBeTruthy();
      return req;
    });
    expect(request.request.headers.get('Authorization')).toBe('Bearer test-token');

    http.get('https://idp.example/realms/a/protocol/openid-connect/token').subscribe();
    const foreign = controller.expectOne('https://idp.example/realms/a/protocol/openid-connect/token');
    expect(foreign.request.headers.has('Authorization')).toBe(false);
  });

  it('sends the call without a header when there is no session', async () => {
    session.getAccessToken = () => Promise.resolve(null as unknown as string);
    http.get('/api/chat').subscribe();
    const request = await vi.waitFor(() => {
      const [req] = controller.match('/api/chat');
      expect(req).toBeTruthy();
      return req;
    });
    expect(request.request.headers.has('Authorization')).toBe(false);
  });
});

describe('isApiRequest', () => {
  it.each([
    ['/api/users/me', '', true],
    ['/hubs/chat', '', true],
    ['https://api.example/api/users/me', 'https://api.example', true],
    ['https://api.example/hubs/chat', 'https://api.example', true],
    ['https://idp.example/realms/a/protocol/openid-connect/token', '', false],
    ['https://api.example/api/x', '', false],
    ['/assets/logo.svg', '', false],
  ])('%s (apiBaseUrl "%s") -> %s', (url, apiBaseUrl, expected) => {
    expect(isApiRequest(url, apiBaseUrl)).toBe(expected);
  });
});
