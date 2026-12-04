import { AxiosError, InternalAxiosRequestConfig } from 'axios';

import api from './api';
import * as authService from './auth/authService';

jest.mock('./auth/authService', () => ({
  getAccessToken: jest.fn(),
  getSession: jest.fn(),
  refresh: jest.fn(),
  isAuthError: (error: any) => error?.name === 'AuthError',
}));

const mocked = authService as jest.Mocked<typeof authService>;

const authError = () => Object.assign(new Error('expired'), { name: 'AuthError', code: 'session_expired' });

describe('api interceptors', () => {
  let adapter: jest.Mock;
  let sent: Array<string | undefined>;
  let currentToken: string;

  // Stands in for the network: answers with the given statuses, one per call.
  const respondWith = (...statuses: number[]) => {
    adapter.mockImplementation(async (config: InternalAxiosRequestConfig) => {
      // Recorded now: the config object is reused (and mutated) when a request is retried.
      sent.push(config.headers.get('Authorization') as string | undefined);

      const status = statuses.length > 1 ? statuses.shift() as number : statuses[0];
      const response = { data: { status }, status, statusText: '', headers: {}, config };

      if (status >= 400) {
        throw new AxiosError(`Request failed with status code ${status}`, 'ERR_BAD_REQUEST', config, null, response);
      }

      return response;
    });
  };

  // A successful refresh swaps the token that getAccessToken hands out, as the real service does.
  const refreshSucceeds = () => mocked.refresh.mockImplementation(async () => {
    currentToken = 'access-2';

    return { accessToken: 'access-2' } as any;
  });

  beforeEach(() => {
    adapter = jest.fn();
    sent = [];
    currentToken = 'access-1';
    api.defaults.adapter = adapter;
    mocked.getAccessToken.mockReset().mockImplementation(async () => currentToken);
    mocked.getSession.mockReset().mockReturnValue({ accessToken: 'access-1' } as any);
    mocked.refresh.mockReset();
  });

  it('sends the access token as a bearer token', async () => {
    respondWith(200);

    await api.get('/GetAllProducts');

    expect(sent).toEqual(['Bearer access-1']);
  });

  it('sends no Authorization header when nobody is signed in', async () => {
    mocked.getAccessToken.mockResolvedValue(null);
    respondWith(200);

    await api.get('/GetAllProducts');

    expect(sent).toEqual([undefined]);
  });

  it('renews the token and retries once after a 401', async () => {
    refreshSucceeds();
    respondWith(401, 200);

    const response = await api.get('/GetAllProducts');

    expect(response.status).toBe(200);
    expect(mocked.refresh).toHaveBeenCalledTimes(1);
    expect(sent).toEqual(['Bearer access-1', 'Bearer access-2']);
  });

  it('does not retry forever when the renewed token is refused too', async () => {
    refreshSucceeds();
    respondWith(401);

    await expect(api.get('/GetAllProducts')).rejects.toMatchObject({ response: { status: 401 } });

    expect(mocked.refresh).toHaveBeenCalledTimes(1);
    expect(adapter).toHaveBeenCalledTimes(2);
  });

  it('surfaces the original 401 when the session cannot be renewed', async () => {
    mocked.refresh.mockRejectedValue(authError());
    respondWith(401);

    await expect(api.get('/GetAllProducts')).rejects.toMatchObject({ response: { status: 401 } });

    expect(adapter).toHaveBeenCalledTimes(1);
  });

  it('does not try to renew anything for an anonymous 401', async () => {
    mocked.getSession.mockReturnValue(null);
    mocked.getAccessToken.mockResolvedValue(null);
    respondWith(401);

    await expect(api.get('/GetAllProducts')).rejects.toMatchObject({ response: { status: 401 } });

    expect(mocked.refresh).not.toHaveBeenCalled();
  });

  it.each([403, 404, 500])('leaves a %i alone', async (status) => {
    respondWith(status);

    await expect(api.get('/GetAllProducts')).rejects.toMatchObject({ response: { status } });

    expect(mocked.refresh).not.toHaveBeenCalled();
    expect(adapter).toHaveBeenCalledTimes(1);
  });

  it('never sends a request once the session is over', async () => {
    mocked.getAccessToken.mockRejectedValue(authError());
    respondWith(200);

    await expect(api.get('/GetAllProducts')).rejects.toMatchObject({ name: 'AuthError' });

    expect(adapter).not.toHaveBeenCalled();
  });

  it('falls back to the current token when renewing failed only because the server is unreachable', async () => {
    mocked.getAccessToken.mockRejectedValue(new Error('Network Error'));
    respondWith(200);

    await api.get('/GetAllProducts');

    expect(sent).toEqual(['Bearer access-1']);
  });
});