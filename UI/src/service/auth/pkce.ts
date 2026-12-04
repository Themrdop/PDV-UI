// RFC 7636 (PKCE) helpers built on the Web Crypto API.

const base64Url = (bytes: Uint8Array): string => {
  let binary = '';
  bytes.forEach((byte) => {
    binary += String.fromCharCode(byte);
  });

  return btoa(binary).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
};

const randomString = (byteLength: number): string =>
  base64Url(crypto.getRandomValues(new Uint8Array(byteLength)));

// 32 random bytes become 43 characters, the minimum length RFC 7636 allows.
export const createCodeVerifier = (): string => randomString(32);

export const createCodeChallenge = async (verifier: string): Promise<string> => {
  const digest = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(verifier));

  return base64Url(new Uint8Array(digest));
};

// Ties the authorization response to the request that started it (CSRF protection).
export const createState = (): string => randomString(16);