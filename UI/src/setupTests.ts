import { webcrypto } from 'crypto';
import { TextEncoder } from 'util';

// jsdom does not ship the Web Crypto API or TextEncoder that Electron's renderer has.
Object.defineProperty(globalThis, 'crypto', { value: webcrypto, configurable: true });
Object.defineProperty(globalThis, 'TextEncoder', { value: TextEncoder, configurable: true });