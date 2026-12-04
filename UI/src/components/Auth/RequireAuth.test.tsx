import React from 'react';
import { render, screen } from '@testing-library/react';
import { MemoryRouter, Route, Routes } from 'react-router-dom';

import RequireAuth from './RequireAuth';
import { useAuth } from './AuthProvider';

jest.mock('./AuthProvider', () => ({ useAuth: jest.fn() }));

const mockedUseAuth = useAuth as jest.Mock;

const renderGuard = (administratorOnly = false) =>
  render(
    <MemoryRouter initialEntries={['/secret']}>
      <Routes>
        <Route path="/login" element={<div>login page</div>} />
        <Route path="/" element={<div>home page</div>} />
        <Route
          path="/secret"
          element={<RequireAuth administratorOnly={administratorOnly}><div>secret page</div></RequireAuth>}
        />
      </Routes>
    </MemoryRouter>,
  );

describe('RequireAuth', () => {
  it('sends anonymous users to the login page', () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: false, isAdministrator: false });

    renderGuard();

    expect(screen.getByText('login page')).toBeTruthy();
    expect(screen.queryByText('secret page')).toBeNull();
  });

  it('lets signed-in users through', () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: true, isAdministrator: false });

    renderGuard();

    expect(screen.getByText('secret page')).toBeTruthy();
  });

  it('keeps cashiers out of administrator pages', () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: true, isAdministrator: false });

    renderGuard(true);

    expect(screen.getByText('home page')).toBeTruthy();
    expect(screen.queryByText('secret page')).toBeNull();
  });

  it('lets administrators into administrator pages', () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: true, isAdministrator: true });

    renderGuard(true);

    expect(screen.getByText('secret page')).toBeTruthy();
  });

  it('still sends anonymous users to the login page for administrator pages', () => {
    mockedUseAuth.mockReturnValue({ isAuthenticated: false, isAdministrator: false });

    renderGuard(true);

    expect(screen.getByText('login page')).toBeTruthy();
  });
});