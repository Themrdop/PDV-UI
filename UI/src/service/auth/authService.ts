import axios from 'axios';

import {
  API_BASE_URL,
  AUTH_CLIENT_ID,
  AUTH_REDIRECT_URI,
  AUTH_SCOPE,
  TOKEN_EXPIRY_MARGIN_MS,
} from './config';
import { createCodeChallenge, createCodeVerifier, createState } from './pkce';
import {
  Session, clearSession, loadSession, saveSession,
} from './tokenStorage';

export type AuthErrorCode = 'cancelled' | 'failed' | 'session_expired';

export class AuthError extends Error {
  readonly code: AuthErrorCode;

  constructor(code: AuthErrorCode, message: string) {
    super(message);
    this.name = 'AuthError';
    this.code = code;
  }
}

export const isAuthError = (error: unknown): error is AuthError =>
  (error as AuthError | undefined)?.name === 'AuthError';

interface TokenResponse {
  access_token: string;
  refresh_token?: string;
  expires_in: number;
}

interface UserInfoResponse {
  sub: string;
  name: string;
  email: string;
  role: string;
}

// No interceptors on purpose: this client must never attach, or try to refresh, the tokens it is requesting.
const authClient = axios.create({ baseURL: API_BASE_URL });

// Opens the hosted login page and resolves with the URL the server redirected to (null if the user gave up).
export type Authorizer = (authorizeUrl: string, redirectUri: string) => Promise<string | null>;

// The login page is served by the API, so Electron's main process shows it in a window of its own and hands
// back the redirect (see public/authWindow.js).
const electronAuthorizer: Authorizer = (authorizeUrl, redirectUri) => {
  const { ipcRenderer } = window.require('electron');

  return ipcRenderer.invoke('auth:authorize', { url: authorizeUrl, redirectUri });
};

let authorizer: Authorizer = electronAuthorizer;

export const setAuthorizer = (value: Authorizer): void => {
  authorizer = value;
};

type Listener = (session: Session | null) => void;

const listeners = new Set<Listener>();
let current: Session | null = loadSession();
let refreshInFlight: Promise<Session> | null = null;

const setSession = (session: Session | null): void => {
  current = session;

  if (session) {
    saveSession(session);
  } else {
    clearSession();
  }

  listeners.forEach((listener) => listener(session));
};

export const getSession = (): Session | null => current;

export const subscribe = (listener: Listener): (() => void) => {
  listeners.add(listener);

  return () => {
    listeners.delete(listener);
  };
};

const requestTokens = async (params: Record<string, string>): Promise<TokenResponse> => {
  const { data } = await authClient.post<TokenResponse>(
    '/connect/token',
    new URLSearchParams(params).toString(),
    { headers: { 'Content-Type': 'application/x-www-form-urlencoded' } },
  );

  return data;
};

// 400/401 from the token endpoint: the server understood the request and said no (as opposed to being unreachable).
const isRejectedByServer = (error: unknown): boolean =>
  axios.isAxiosError(error) && (error.response?.status === 400 || error.response?.status === 401);

const fetchUser = async (accessToken: string) => {
  const { data } = await authClient.get<UserInfoResponse>('/connect/userinfo', {
    headers: { Authorization: `Bearer ${accessToken}` },
  });

  return {
    id: data.sub, name: data.name, email: data.email, role: data.role,
  };
};

export const login = async (): Promise<Session> => {
  const verifier = createCodeVerifier();
  const state = createState();
  const query = new URLSearchParams({
    response_type: 'code',
    client_id: AUTH_CLIENT_ID,
    redirect_uri: AUTH_REDIRECT_URI,
    scope: AUTH_SCOPE,
    state,
    code_challenge: await createCodeChallenge(verifier),
    code_challenge_method: 'S256',
  });

  let callbackUrl: string | null;

  try {
    callbackUrl = await authorizer(`${API_BASE_URL}/connect/authorize?${query.toString()}`, AUTH_REDIRECT_URI);
  } catch (error) {
    throw new AuthError('failed', 'No se pudo abrir la página de inicio de sesión.');
  }

  if (!callbackUrl) {
    throw new AuthError('cancelled', 'Se canceló el inicio de sesión.');
  }

  const response = new URLSearchParams(callbackUrl.slice(callbackUrl.indexOf('?') + 1));

  if (response.get('state') !== state) {
    throw new AuthError('failed', 'La respuesta del inicio de sesión no es válida.');
  }

  const code = response.get('code');

  if (response.get('error') || !code) {
    throw new AuthError('failed', 'No se pudo iniciar sesión.');
  }

  try {
    const tokens = await requestTokens({
      grant_type: 'authorization_code',
      client_id: AUTH_CLIENT_ID,
      code,
      redirect_uri: AUTH_REDIRECT_URI,
      code_verifier: verifier,
    });

    if (!tokens.refresh_token) {
      throw new AuthError('failed', 'No se pudo iniciar sesión.');
    }

    const session: Session = {
      accessToken: tokens.access_token,
      refreshToken: tokens.refresh_token,
      expiresAt: Date.now() + tokens.expires_in * 1000,
      user: await fetchUser(tokens.access_token),
    };

    setSession(session);

    return session;
  } catch (error) {
    if (isAuthError(error)) {
      throw error;
    }

    throw new AuthError(
      'failed',
      isRejectedByServer(error) ? 'No se pudo iniciar sesión.' : 'No se pudo conectar con el servidor.',
    );
  }
};

// Refresh tokens are single use, so concurrent callers must share one request: a second one would present an
// already-consumed token and end the session.
export const refresh = (): Promise<Session> => {
  if (refreshInFlight) {
    return refreshInFlight;
  }

  const snapshot = current;

  if (!snapshot) {
    return Promise.reject(new AuthError('session_expired', 'La sesión expiró.'));
  }

  refreshInFlight = (async () => {
    try {
      const tokens = await requestTokens({
        grant_type: 'refresh_token',
        client_id: AUTH_CLIENT_ID,
        refresh_token: snapshot.refreshToken,
      });

      // Signed out (or in again) while the request was in flight: do not bring the old session back.
      if (current?.refreshToken !== snapshot.refreshToken) {
        throw new AuthError('session_expired', 'La sesión expiró.');
      }

      const session: Session = {
        ...snapshot,
        accessToken: tokens.access_token,
        refreshToken: tokens.refresh_token || snapshot.refreshToken,
        expiresAt: Date.now() + tokens.expires_in * 1000,
      };

      setSession(session);

      return session;
    } catch (error) {
      if (isRejectedByServer(error)) {
        setSession(null);

        throw new AuthError('session_expired', 'La sesión expiró.');
      }

      // Unreachable server or similar: keep the session so the next request can try again.
      throw error;
    } finally {
      refreshInFlight = null;
    }
  })();

  return refreshInFlight;
};

export const getAccessToken = async (): Promise<string | null> => {
  if (!current) {
    return null;
  }

  if (current.expiresAt - Date.now() > TOKEN_EXPIRY_MARGIN_MS) {
    return current.accessToken;
  }

  return (await refresh()).accessToken;
};

export const logout = async (): Promise<void> => {
  const session = current;

  // Locally first: a failing network must never leave someone signed in.
  setSession(null);

  if (!session) {
    return;
  }

  try {
    await authClient.post(
      '/connect/revoke',
      new URLSearchParams({
        client_id: AUTH_CLIENT_ID,
        token: session.refreshToken,
        token_type_hint: 'refresh_token',
      }).toString(),
      { headers: { 'Content-Type': 'application/x-www-form-urlencoded' } },
    );
  } catch (error) {
    // Best effort: the refresh token expires on its own.
  }
};