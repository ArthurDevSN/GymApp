// Chave da conta e credenciais derivadas dela, iguais às do app: AccountKey.cs e SyncKeys.cs, em
// src/GymTrack.Application/Sync. Mudou lá, mude aqui e em tests/GymTrack.Server.Tests/web/keys.test.mjs.
// Funciona no navegador (Web Crypto) e no Node 20+, onde roda o teste.

const ALPHABET = '0123456789ABCDEFGHJKMNPQRSTVWXYZ';
const KEY_CHARS = 28;
const SECRET_BYTES = 16;
const CHECKSUM_LABEL = 'GymTrack.AccountKey.v1';
const SALT = 'GymTrack.Sync.v1';
const utf8 = new TextEncoder();

/** Tira espaços e traços, passa para maiúsculas e troca O por 0 e I ou L por 1 (como o Base32 de Crockford). */
export function normalizeKey(text) {
  let normalized = '';
  for (const c of String(text ?? '')) {
    if (/\s/u.test(c) || c === '-' || c === '\u2013' || c === '\u2014') continue;
    const upper = c.toUpperCase();
    normalized += upper === 'O' ? '0' : upper === 'I' || upper === 'L' ? '1' : upper;
  }
  return normalized;
}

/**
 * Lê a chave digitada: { secret } com os 16 bytes, ou { error } com 'empty', 'length', 'character' ou 'checksum'.
 * Os 28 caracteres de 5 bits levam os 128 bits da chave e mais 12 de verificação (início do SHA-256 do rótulo + chave).
 */
export async function parseAccountKey(text) {
  const normalized = normalizeKey(text);
  if (normalized.length === 0) return { error: 'empty' };
  if (normalized.length !== KEY_CHARS) return { error: 'length' };

  const secret = new Uint8Array(SECRET_BYTES);
  let buffer = 0;
  let bits = 0;
  let next = 0;
  for (const c of normalized) {
    const value = ALPHABET.indexOf(c);
    if (value < 0) return { error: 'character' };
    buffer = ((buffer << 5) | value) & 0xFFFFF; // nunca sobram mais de 12 bits por ler
    bits += 5;
    if (next < SECRET_BYTES && bits >= 8) {
      bits -= 8;
      secret[next++] = (buffer >> bits) & 0xFF;
    }
  }
  return (buffer & 0xFFF) === await checksum(secret) ? { secret } : { error: 'checksum' };
}

/** Identificador da conta (32 hexadecimais) e segredo de acesso (Base64url), por HKDF-SHA256 com os rótulos do app. */
export async function deriveCredentials(secret) {
  const key = await globalThis.crypto.subtle.importKey('raw', secret, 'HKDF', false, ['deriveBits']);
  const derive = async (label, bytes) => new Uint8Array(await globalThis.crypto.subtle.deriveBits(
    { name: 'HKDF', hash: 'SHA-256', salt: utf8.encode(SALT), info: utf8.encode(label) }, key, bytes * 8));
  return {
    accountId: toHex(await derive('account-id', 16)),
    authSecret: toBase64Url(await derive('auth', 32)),
  };
}

async function checksum(secret) {
  const label = utf8.encode(CHECKSUM_LABEL);
  const input = new Uint8Array(label.length + secret.length);
  input.set(label);
  input.set(secret, label.length);
  const hash = new Uint8Array(await globalThis.crypto.subtle.digest('SHA-256', input));
  return (hash[0] << 4) | (hash[1] >> 4);
}

function toHex(bytes) {
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}

function toBase64Url(bytes) {
  return btoa(String.fromCharCode(...bytes)).replace(/\+/g, '-').replace(/\//g, '_').replace(/=+$/, '');
}
