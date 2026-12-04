import { createCodeChallenge, createCodeVerifier, createState } from './pkce';

describe('pkce', () => {
  it('derives the challenge exactly as RFC 7636 appendix B does', async () => {
    const challenge = await createCodeChallenge('dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk');

    expect(challenge).toBe('E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM');
  });

  it('creates verifiers that satisfy the length and alphabet the server demands', () => {
    const verifier = createCodeVerifier();

    expect(verifier).toMatch(/^[A-Za-z0-9._~-]{43,128}$/);
  });

  it('never repeats a verifier or a state', () => {
    expect(createCodeVerifier()).not.toBe(createCodeVerifier());
    expect(createState()).not.toBe(createState());
  });

  it('produces a challenge the server accepts (43 base64url characters)', async () => {
    expect(await createCodeChallenge(createCodeVerifier())).toMatch(/^[A-Za-z0-9_-]{43}$/);
  });
});