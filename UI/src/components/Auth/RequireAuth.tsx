import React from 'react';
import { Navigate, useLocation } from 'react-router-dom';

import { useAuth } from './AuthProvider';

interface Props {
  children: JSX.Element;
  // Hides pages the API would refuse anyway (the API remains the one enforcing it).
  administratorOnly?: boolean;
}

const RequireAuth: React.FC<Props> = ({ children, administratorOnly = false }) => {
  const { isAuthenticated, isAdministrator } = useAuth();
  const location = useLocation();

  if (!isAuthenticated) {
    return <Navigate to="/login" replace state={{ from: location }} />;
  }

  if (administratorOnly && !isAdministrator) {
    return <Navigate to="/" replace />;
  }

  return children;
};

export default RequireAuth;