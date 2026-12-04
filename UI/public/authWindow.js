const { BrowserWindow } = require('electron');

/**
 * Shows the login page served by the API (the OAuth 2.0 authorization endpoint) in a window of its own and
 * resolves with the URL the server redirects to (which carries the authorization code), or with null when
 * the window is closed before that. The redirect target is never loaded: it is intercepted and cancelled.
 *
 * The window is deliberately locked down because it renders remote content and receives the user's password:
 * no Node.js, context isolation, sandbox, an in-memory session and no way to leave the server's origin.
 */
function authorize({ parent, url, redirectUri }) {
  return new Promise((resolve, reject) => {
    if (typeof redirectUri !== 'string' || redirectUri.length === 0) {
      throw new Error('redirectUri is required');
    }

    const target = new URL(url);

    if (target.protocol !== 'https:' && target.protocol !== 'http:') {
      throw new Error('The authorization URL must be http(s)');
    }

    const win = new BrowserWindow({
      parent: parent || undefined,
      modal: Boolean(parent),
      width: 480,
      height: 640,
      autoHideMenuBar: true,
      title: 'Iniciar sesión',
      webPreferences: {
        nodeIntegration: false,
        contextIsolation: true,
        sandbox: true,
        webSecurity: true,
        // No "persist:" prefix: cookies and form data live in memory and die with the window.
        partition: `pdv-auth-${Date.now()}`,
      },
    });

    let settled = false;

    const finish = (settle, value) => {
      if (settled) {
        return;
      }

      settled = true;
      settle(value);

      if (!win.isDestroyed()) {
        win.close();
      }
    };

    const isCallback = (candidate) => typeof candidate === 'string' && candidate.startsWith(redirectUri);

    // Returns true when the navigation was the redirect back to the app.
    const intercept = (event, candidate) => {
      if (!isCallback(candidate)) {
        return false;
      }

      event.preventDefault();
      finish(resolve, candidate);

      return true;
    };

    const { webContents } = win;

    webContents.on('will-redirect', (event, candidate) => {
      intercept(event, candidate);
    });

    webContents.on('will-navigate', (event, candidate) => {
      if (intercept(event, candidate)) {
        return;
      }

      let origin;

      try {
        origin = new URL(candidate).origin;
      } catch (error) {
        origin = null;
      }

      if (origin !== target.origin) {
        event.preventDefault();
      }
    });

    // Safety net for platforms/URLs where the redirect is not reported as a navigation event.
    webContents.on('did-fail-load', (event, errorCode, errorDescription, validatedURL, isMainFrame) => {
      if (!isMainFrame) {
        return;
      }

      if (isCallback(validatedURL)) {
        finish(resolve, validatedURL);
      } else if (errorCode !== -3) { // -3 (ERR_ABORTED) is what cancelling a navigation reports
        finish(reject, new Error(`load_failed: ${errorDescription}`));
      }
    });

    webContents.setWindowOpenHandler(() => ({ action: 'deny' }));

    win.on('closed', () => finish(resolve, null));

    win.loadURL(url).catch(() => {
      // Reported through did-fail-load.
    });
  });
}

module.exports = { authorize };