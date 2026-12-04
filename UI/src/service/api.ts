import axios, { AxiosError, InternalAxiosRequestConfig } from 'axios';

import { API_BASE_URL } from './auth/config';
import {
  getAccessToken, getSession, isAuthError, refresh,
} from './auth/authService';

const api = axios.create({
  baseURL: API_BASE_URL,
});

type RetriableConfig = InternalAxiosRequestConfig & { retriedAfterRefresh?: boolean };

api.interceptors.request.use(async (config) => {
  let token: string | null;

  try {
    token = await getAccessToken();
  } catch (error) {
    if (isAuthError(error)) {
      // The session is over: never send the request anonymously.
      throw error;
    }

    // Server unreachable while refreshing: let the request itself fail the way it always did.
    token = getSession()?.accessToken ?? null;
  }

  if (token) {
    config.headers.set('Authorization', `Bearer ${token}`);
  }

  return config;
});

api.interceptors.response.use(undefined, async (error: AxiosError) => {
  const original = error.config as RetriableConfig | undefined;

  // The token may have been revoked or expired between the check and the request: renew it and retry once.
  if (error.response?.status === 401 && original && !original.retriedAfterRefresh && getSession()) {
    original.retriedAfterRefresh = true;

    let accessToken: string;

    try {
      accessToken = (await refresh()).accessToken;
    } catch (refreshError) {
      return Promise.reject(error);
    }

    original.headers.set('Authorization', `Bearer ${accessToken}`);

    return api(original);
  }

  return Promise.reject(error);
});

export default api;
