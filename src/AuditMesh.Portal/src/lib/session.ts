import 'server-only';

import { createCipheriv, createDecipheriv, randomBytes } from 'node:crypto';
import { readFileSync } from 'node:fs';

export const sessionCookie = 'auditmesh-session';
export const sessionSeconds = 8 * 60 * 60;

const algorithm = 'aes-256-gcm';
const ivBytes = 12;
const tagBytes = 16;

interface Session {
  token: string;
  expiresAt: number;
}

declare global {
  var auditmeshSessionKey: Buffer | undefined;
}

/** Without a configured key a restart signs everybody out. In development the module is loaded several times, the key is not. */
function key(): Buffer {
  const file = process.env.PORTAL_SESSION_KEY_FILE;
  const configured = file ? readFileSync(file, 'utf8').trim() : process.env.PORTAL_SESSION_KEY;
  if (file || configured) {
    const value = Buffer.from(configured ?? '', 'base64');
    if (value.length !== 32) {
      throw new Error('The session key must be 32 bytes in base64.');
    }

    return value;
  }

  globalThis.auditmeshSessionKey ??= randomBytes(32);
  return globalThis.auditmeshSessionKey;
}

/** The browser keeps the access token only in this form and cannot read it. */
export function seal(token: string, now = Date.now()): string {
  const iv = randomBytes(ivBytes);
  const cipher = createCipheriv(algorithm, key(), iv);
  const session: Session = { token, expiresAt: now + sessionSeconds * 1000 };
  const body = Buffer.concat([cipher.update(JSON.stringify(session), 'utf8'), cipher.final()]);
  return Buffer.concat([iv, cipher.getAuthTag(), body]).toString('base64url');
}

/** Null for a missing, changed, foreign or expired value. */
export function open(sealed: string | undefined, now = Date.now()): string | null {
  if (!sealed) {
    return null;
  }

  const encryption = key();
  try {
    const bytes = Buffer.from(sealed, 'base64url');
    const decipher = createDecipheriv(algorithm, encryption, bytes.subarray(0, ivBytes), { authTagLength: tagBytes });
    decipher.setAuthTag(bytes.subarray(ivBytes, ivBytes + tagBytes));
    const text = Buffer.concat([decipher.update(bytes.subarray(ivBytes + tagBytes)), decipher.final()]).toString('utf8');
    const session = JSON.parse(text) as Session;
    return session.expiresAt > now ? session.token : null;
  } catch {
    return null;
  }
}
