import { createCodeChallenge } from './pkce';

const mockPost = jest.fn();
const mockGet = jest.fn();

jest.mock('axios', () => ({
  __esModule: true,
  default: {
    create: () => ({
      post: (...args: unknown[]) => mockPost(...args),
      get: (...args: unknown[]) => mockGet(...args),
    }),
    isAxiosError: (error: any) => Boolean(error && error.isAxiosError),
  },
}));

type Service = typeof import('./authService');

const STORAGE_KEY = 'pdv.auth.session';

const axiosError = (status?: number) =>
  Object.assign(new Error('request failed'), { isAxiosError: true, response: status ? { status } : undefined });

const tokens = (access: string, refresh: string, expiresIn = 900) => ({
  data: { access_token: access, refresh_token: refresh, expires_in: expiresIn },
});

const userInfo = { data: { sub: 'u1', name: 'Ana Admin', email: 'ana@pdv.test', role: 'Administrador' } };

// What the Electron main process does: report the URL the server redirected to, echoing the request's state.
const redirectWith = (code: string, overrides: Record<string, string> = {}) => async (url: string) => {
  const state = new URL(url).searchParams.get('state') as string;
  const query = new URLSearchParams({ code, state, ...overrides });

  return `com.electron.pdv:/oauth2redirect?${query.toString()}`;
};

describe('authService', () => {
  let service: Service;

  const signIn = async (expiresIn = 900) => {
    mockPost.mockResolvedValueOnce(tokens('access-1', 'refresh-1', expiresIn));
    mockGet.mockResolvedValueOnce(userInfo);
    service.setAuthorizer(redirectWith('the-code'));

    const session = await service.login();
    mockPost.mockClear();

    return session;
  };

  beforeEach(() => {
    jest.resetModules();
    sessionStorage.clear();
    mockPost.mockReset();
    mockGet.mockReset();
    service = require('./authService');
  });

  describe('login', () => {
    it('runs the authorization code flow with PKCE and stores the session', async () => {
      mockPost.mockResolvedValueOnce(tokens('access-1', 'refresh-1'));
      mockGet.mockResolvedValueOnce(userInfo);
      let authorizeUrl = '';
      service.setAuthorizer(async (url, redirectUri) => {
        authorizeUrl = url;
        expect(redirectUri).toBe('com.electron.pdv:/oauth2redirect');

        return redirectWith('the-code')(url);
      });

      const session = await service.login();

      const authorize = new URL(authorizeUrl);
      expect(authorize.pathname).toBe('/connect/authorize');
      expect(Object.fromEntries(authorize.searchParams)).toMatchObject({
        response_type: 'code',
        client_id: 'pdv-ui',
        redirect_uri: 'com.electron.pdv:/oauth2redirect',
        scope: 'api',
        code_challenge_method: 'S256',
      });

      const [path, body, config] = mockPost.mock.calls[0];
      const form = new URLSearchParams(body);
      expect(path).toBe('/connect/token');
      expect(config.headers['Content-Type']).toBe('application/x-www-form-urlencoded');
      expect(Object.fromEntries(form)).toMatchObject({
        grant_type: 'authorization_code',
        client_id: 'pdv-ui',
        code: 'the-code',
        redirect_uri: 'com.electron.pdv:/oauth2redirect',
      });
      // The verifier sent to the token endpoint is the one whose hash was sent to the authorization endpoint.
      expect(authorize.searchParams.get('code_challenge')).toBe(await createCodeChallenge(form.get('code_verifier') as string));

      expect(mockGet.mock.calls[0][1].headers.Authorization).toBe('Bearer access-1');
      expect(session.user).toEqual({ id: 'u1', name: 'Ana Admin', email: 'ana@pdv.test', role: 'Administrador' });
      expect(service.getSession()).toBe(session);
      expect(JSON.parse(sessionStorage.getItem(STORAGE_KEY) as string)).toMatchObject({ accessToken: 'access-1', refreshToken: 'refresh-1' });
    });

    it('rejects a response whose state does not match (CSRF protection) without exchanging the code', async () => {
      service.setAuthorizer(redirectWith('the-code', { state: 'forged' }));

      await expect(service.login()).rejects.toMatchObject({ name: 'AuthError', code: 'failed' });
      expect(mockPost).not.toHaveBeenCalled();
      expect(service.getSession()).toBeNull();
    });

    it('reports a closed login window as cancelled', async () => {
      service.setAuthorizer(async () => null);

      await expect(service.login()).rejects.toMatchObject({ code: 'cancelled' });
    });

    it('fails when the server answers with an authorization error', async () => {
      service.setAuthorizer(async (url) => {
        const state = new URL(url).searchParams.get('state');

        return `com.electron.pdv:/oauth2redirect?error=access_denied&state=${state}`;
      });

      await expect(service.login()).rejects.toMatchObject({ code: 'failed' });
      expect(mockPost).not.toHaveBeenCalled();
    });

    it('fails when the login window cannot be opened', async () => {
      service.setAuthorizer(async () => { throw new Error('window.require is not a function'); });

      await expect(service.login()).rejects.toMatchObject({ code: 'failed' });
    });

    it('distinguishes a rejected code from an unreachable server', async () => {
      service.setAuthorizer(redirectWith('the-code'));

      mockPost.mockRejectedValueOnce(axiosError(400));
      await expect(service.login()).rejects.toMatchObject({ code: 'failed', message: 'No se pudo iniciar sesión.' });

      mockPost.mockRejectedValueOnce(axiosError());
      await expect(service.login()).rejects.toMatchObject({ code: 'failed', message: 'No se pudo conectar con el servidor.' });
      expect(service.getSession()).toBeNull();
    });

    it('does not sign in when the server issues no refresh token', async () => {
      service.setAuthorizer(redirectWith('the-code'));
      mockPost.mockResolvedValueOnce({ data: { access_token: 'access-1', expires_in: 900 } });

      await expect(service.login()).rejects.toMatchObject({ code: 'failed' });
      expect(service.getSession()).toBeNull();
    });
  });

  describe('refresh', () => {
    it('rotates the refresh token and persists the new session', async () => {
      await signIn();
      mockPost.mockResolvedValueOnce(tokens('access-2', 'refresh-2'));

      const session = await service.refresh();

      const form = new URLSearchParams(mockPost.mock.calls[0][1]);
      expect(Object.fromEntries(form)).toEqual({ grant_type: 'refresh_token', client_id: 'pdv-ui', refresh_token: 'refresh-1' });
      expect(session).toMatchObject({ accessToken: 'access-2', refreshToken: 'refresh-2' });
      expect(session.user.id).toBe('u1');
      expect(JSON.parse(sessionStorage.getItem(STORAGE_KEY) as string).refreshToken).toBe('refresh-2');
    });

    it('shares one request between concurrent callers, because a refresh token works only once', async () => {
      await signIn();
      let resolveRequest: (value: unknown) => void = () => undefined;
      mockPost.mockImplementationOnce(() => new Promise((resolve) => { resolveRequest = resolve; }));

      const first = service.refresh();
      const second = service.refresh();
      resolveRequest(tokens('access-2', 'refresh-2'));

      const [a, b] = await Promise.all([first, second]);
      expect(a).toBe(b);
      expect(mockPost).toHaveBeenCalledTimes(1);
    });

    it('ends the session when the server rejects the refresh token', async () => {
      await signIn();
      const listener = jest.fn();
      service.subscribe(listener);
      mockPost.mockRejectedValueOnce(axiosError(400));

      await expect(service.refresh()).rejects.toMatchObject({ code: 'session_expired' });

      expect(service.getSession()).toBeNull();
      expect(sessionStorage.getItem(STORAGE_KEY)).toBeNull();
      expect(listener).toHaveBeenLastCalledWith(null);
    });

    it('keeps the session when the server cannot be reached', async () => {
      await signIn();
      mockPost.mockRejectedValueOnce(axiosError());

      await expect(service.refresh()).rejects.toMatchObject({ isAxiosError: true });

      expect(service.getSession()).not.toBeNull();
    });

    it('does not bring a session back after the user signed out meanwhile', async () => {
      await signIn();
      let resolveRequest: (value: unknown) => void = () => undefined;
      mockPost.mockImplementationOnce(() => new Promise((resolve) => { resolveRequest = resolve; }));

      const pending = service.refresh();
      mockPost.mockResolvedValueOnce({});
      await service.logout();
      resolveRequest(tokens('access-2', 'refresh-2'));

      await expect(pending).rejects.toMatchObject({ code: 'session_expired' });
      expect(service.getSession()).toBeNull();
      expect(sessionStorage.getItem(STORAGE_KEY)).toBeNull();
    });

    it('rejects when there is no session', async () => {
      await expect(service.refresh()).rejects.toMatchObject({ code: 'session_expired' });
    });
  });

  describe('getAccessToken', () => {
    it('is null without a session', async () => {
      expect(await service.getAccessToken()).toBeNull();
    });

    it('returns the current token while it is comfortably valid', async () => {
      await signIn(900);

      expect(await service.getAccessToken()).toBe('access-1');
      expect(mockPost).not.toHaveBeenCalled();
    });

    it('refreshes first when the token is about to expire', async () => {
      await signIn(10);
      mockPost.mockResolvedValueOnce(tokens('access-2', 'refresh-2'));

      expect(await service.getAccessToken()).toBe('access-2');
      expect(mockPost).toHaveBeenCalledTimes(1);
    });
  });

  describe('logout', () => {
    it('clears the session and revokes the refresh token', async () => {
      await signIn();
      const listener = jest.fn();
      service.subscribe(listener);
      mockPost.mockResolvedValueOnce({});

      await service.logout();

      expect(service.getSession()).toBeNull();
      expect(sessionStorage.getItem(STORAGE_KEY)).toBeNull();
      expect(listener).toHaveBeenCalledWith(null);
      const [path, body] = mockPost.mock.calls[0];
      expect(path).toBe('/connect/revoke');
      expect(Object.fromEntries(new URLSearchParams(body))).toMatchObject({ client_id: 'pdv-ui', token: 'refresh-1', token_type_hint: 'refresh_token' });
    });

    it('signs out locally even when the server cannot be reached', async () => {
      await signIn();
      mockPost.mockRejectedValueOnce(axiosError());

      await expect(service.logout()).resolves.toBeUndefined();

      expect(service.getSession()).toBeNull();
    });
  });

  describe('subscribe', () => {
    it('stops notifying after unsubscribing', async () => {
      const listener = jest.fn();
      const unsubscribe = service.subscribe(listener);
      unsubscribe();

      await signIn();

      expect(listener).not.toHaveBeenCalled();
    });
  });

  it('restores a valid session from storage and ignores a corrupt one', () => {
    const stored = { accessToken: 'a', refreshToken: 'r', expiresAt: Date.now() + 60000, user: { id: 'u1', name: 'n', email: 'e', role: 'Dependiente' } };
    sessionStorage.setItem(STORAGE_KEY, JSON.stringify(stored));
    jest.resetModules();
    expect(require('./authService').getSession()).toEqual(stored);

    sessionStorage.setItem(STORAGE_KEY, '{not json');
    jest.resetModules();
    expect(require('./authService').getSession()).toBeNull();

    sessionStorage.setItem(STORAGE_KEY, JSON.stringify({ accessToken: 'a' }));
    jest.resetModules();
    expect(require('./authService').getSession()).toBeNull();
  });
});