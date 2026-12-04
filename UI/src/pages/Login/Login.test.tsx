import React from 'react';
import {
  fireEvent, render, screen, waitFor,
} from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';

import Login from './index';
import { useAuth } from '../../components/Auth/AuthProvider';
import { AuthError } from '../../service/auth/authService';

jest.mock('../../components/Auth/AuthProvider', () => ({ useAuth: jest.fn() }));

const mockedUseAuth = useAuth as jest.Mock;

const renderLogin = (state?: unknown) =>
  render(
    <MemoryRouter initialEntries={[{ pathname: '/login', state }]}>
      <Routes>
        <Route path="/login" element={<Login />} />
        <Route path="/" element={<div>home page</div>} />
        <Route path="/product" element={<div>product page</div>} />
      </Routes>
    </MemoryRouter>,
  );

describe('Login page', () => {
  it('starts the sign-in when the button is pressed and shows progress', async () => {
    let finish: () => void = () => undefined;
    const login = jest.fn(() => new Promise<void>((resolve) => { finish = resolve; }));
    mockedUseAuth.mockReturnValue({ isAuthenticated: false, login });
    renderLogin();

    fireEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));

    await waitFor(() => expect(screen.getByRole('button').hasAttribute('disabled')).toBe(true));
    expect(login).toHaveBeenCalledTimes(1);
    expect(screen.getByRole('button').textContent).toContain('Esperando');

    finish();
    await waitFor(() => expect(screen.getByRole('button').hasAttribute('disabled')).toBe(false));
  });

  it('shows why the sign-in failed', async () => {
    mockedUseAuth.mockReturnValue({
      isAuthenticated: false,
      login: jest.fn().mockRejectedValue(new AuthError('failed', 'No se pudo conectar con el servidor.')),
    });
    renderLogin();

    fireEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));

    expect(await screen.findByText('No se pudo conectar con el servidor.')).toBeTruthy();
  });

  it('stays quiet when the user just closes the login window', async () => {
    const login = jest.fn().mockRejectedValue(new AuthError('cancelled', 'Se canceló el inicio de sesión.'));
    mockedUseAuth.mockReturnValue({ isAuthenticated: false, login });
    renderLogin();

    fireEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));

    await waitFor(() => expect(login).toHaveBeenCalled());
    await waitFor(() => expect(screen.getByRole('button').hasAttribute('disabled')).toBe(false));
    expect(screen.queryByRole('alert')).toBeNull();
  });

  it('shows a generic message for unexpected errors', async () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: false, login: jest.fn().mockRejectedValue(new Error('boom')) });
    renderLogin();

    fireEvent.click(screen.getByRole('button', { name: 'Iniciar sesión' }));

    expect(await screen.findByText('No se pudo iniciar sesión.')).toBeTruthy();
  });

  it('goes to the home page once signed in', async () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: true, login: jest.fn() });

    renderLogin();

    expect(await screen.findByText('home page')).toBeTruthy();
  });

  it('returns to the page the user originally asked for', async () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: true, login: jest.fn() });

    renderLogin({ from: { pathname: '/product' } });

    expect(await screen.findByText('product page')).toBeTruthy();
  });
});