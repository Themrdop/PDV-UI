// REACT_APP_API_URL lets a developer point the app at a local API without touching the code.
export const API_BASE_URL = 'http://localhost:5056';

// Must match the "pdv-ui" client registered in the API (Auth:Clients:pdv-ui).
export const AUTH_CLIENT_ID = 'pdv-ui';
// Never actually loaded: the Electron main process intercepts the redirect to it (see public/authWindow.js).
export const AUTH_REDIRECT_URI = 'com.electron.pdv:/oauth2redirect';
export const AUTH_SCOPE = 'api';

// Refresh a little before the access token really expires.
export const TOKEN_EXPIRY_MARGIN_MS = 30 * 1000;