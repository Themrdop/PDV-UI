import React, { useEffect, useState } from 'react';
import { Alert, Button } from 'react-bootstrap';
import { useLocation, useNavigate } from 'react-router-dom';
import 'bootstrap/dist/css/bootstrap.min.css';

import LogoImg from '../../assets/logo.png';
import { useAuth } from '../../components/Auth/AuthProvider';
import { isAuthError } from '../../service/auth/authService';

import * as s from './styled';

// Credentials are never typed into the app: the login page is served by the API and shown in its own window.
const Login: React.FC = () => {
  const { isAuthenticated, login } = useAuth();
  const navigate = useNavigate();
  const location = useLocation();
  const [signingIn, setSigningIn] = useState(false);
  const [error, setError] = useState<string | null>(null);

  const from = (location.state as { from?: { pathname?: string } } | null)?.from?.pathname || '/';

  useEffect(() => {
    if (isAuthenticated) {
      navigate(from, { replace: true });
    }
  }, [isAuthenticated, from, navigate]);

  const handleSignIn = async () => {
    setSigningIn(true);
    setError(null);

    try {
      await login();
    } catch (signInError) {
      // Closing the login window is the user's choice, not something to complain about.
      if (!(isAuthError(signInError) && signInError.code === 'cancelled')) {
        setError(isAuthError(signInError) ? signInError.message : 'No se pudo iniciar sesión.');
      }
    } finally {
      setSigningIn(false);
    }
  };

  return (
    <s.LoginWrapper>
      <s.LoginCard>
        <img src={LogoImg} alt="Logo" />
        <h1>Punto de venta</h1>
        <p>Inicie sesión para continuar</p>
        {error && <Alert variant="danger">{error}</Alert>}
        <Button variant="primary" size="lg" className="w-100" disabled={signingIn} onClick={handleSignIn} autoFocus>
          {signingIn ? 'Esperando inicio de sesión...' : 'Iniciar sesión'}
        </Button>
      </s.LoginCard>
    </s.LoginWrapper>
  );
};

export default Login;