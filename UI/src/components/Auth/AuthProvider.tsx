import React, {
  createContext, useContext, useEffect, useMemo, useState,
} from 'react';

import { AuthUser, ROLE_ADMINISTRATOR } from '../../models/models';
import {
  getSession, login, logout, subscribe,
} from '../../service/auth/authService';
import { Session } from '../../service/auth/tokenStorage';

export interface AuthContextValue {
  user: AuthUser | null;
  isAuthenticated: boolean;
  isAdministrator: boolean;
  login: () => Promise<void>;
  logout: () => Promise<void>;
}

const AuthContext = createContext<AuthContextValue | undefined>(undefined);

export const AuthProvider: React.FC<{ children: React.ReactNode }> = ({ children }) => {
  const [session, setSession] = useState<Session | null>(getSession);

  useEffect(() => {
    // Catch anything that happened between the first render and this effect, then follow the service.
    setSession(getSession());

    return subscribe(setSession);
  }, []);

  const value = useMemo<AuthContextValue>(() => ({
    user: session?.user ?? null,
    isAuthenticated: session !== null,
    isAdministrator: session?.user.role === ROLE_ADMINISTRATOR,
    login: async () => {
      await login();
    },
    logout,
  }), [session]);

  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>;
};

export const useAuth = (): AuthContextValue => {
  const context = useContext(AuthContext);

  if (!context) {
    throw new Error('useAuth must be used inside an AuthProvider');
  }

  return context;
};