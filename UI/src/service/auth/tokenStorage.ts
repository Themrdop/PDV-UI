import { AuthUser } from '../../models/models';

export interface Session {
  accessToken: string;
  refreshToken: string;
  // Epoch milliseconds at which the access token expires.
  expiresAt: number;
  user: AuthUser;
}

const STORAGE_KEY = 'pdv.auth.session';

// sessionStorage on purpose: signing in is required again after the app is closed, so no long-lived
// credential is left on the terminal's disk.
const storage = (): Storage | null => {
  try {
    return window.sessionStorage;
  } catch (error) {
    return null;
  }
};

const isSession = (value: any): value is Session =>
  !!value &&
  typeof value.accessToken === 'string' &&
  typeof value.refreshToken === 'string' &&
  typeof value.expiresAt === 'number' &&
  !!value.user &&
  typeof value.user.id === 'string' &&
  typeof value.user.role === 'string';

export const loadSession = (): Session | null => {
  try {
    const raw = storage()?.getItem(STORAGE_KEY);
    const parsed = raw ? JSON.parse(raw) : null;

    return isSession(parsed) ? parsed : null;
  } catch (error) {
    return null;
  }
};

export const saveSession = (session: Session): void => {
  storage()?.setItem(STORAGE_KEY, JSON.stringify(session));
};

export const clearSession = (): void => {
  storage()?.removeItem(STORAGE_KEY);
};