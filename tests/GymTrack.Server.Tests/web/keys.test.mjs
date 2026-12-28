// Confere a página de exclusão da conta com os valores fixos dos testes do app (tests/GymTrack.UnitTests/SyncTests.cs).
// Rodar (Node 20+, sem dependências): node --test tests/GymTrack.Server.Tests/web/keys.test.mjs
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { deriveCredentials, normalizeKey, parseAccountKey } from '../../../src/GymTrack.Server/wwwroot/excluir-conta/keys.mjs';

// AccountKey.FromSecret com os bytes 0, 1, ..., 15.
const FIXED_KEY = '000G-40R4-0M30-E209-185G-R38E-1XNZ';
const FIXED_SECRET = Array.from({ length: 16 }, (_, i) => i);

test('lê a chave fixa e devolve os 16 bytes', async () => {
  const parsed = await parseAccountKey(FIXED_KEY);
  assert.equal(parsed.error, undefined);
  assert.deepEqual([...parsed.secret], FIXED_SECRET);
});

test('deriva o mesmo identificador da conta e o mesmo segredo de acesso do app', async () => {
  const credentials = await deriveCredentials(Uint8Array.from(FIXED_SECRET));
  assert.deepEqual(credentials, {
    accountId: '031340c45d414b0b15b1d212ff7182cd',
    authSecret: 'EwJgwJcGeG87_X9mD2tR298tiZnySJm3h7_jZ4AjurE',
  });
});

test('aceita os mesmos jeitos de digitar que o app', async () => {
  for (const typed of [
    '000g40r40m30e209185gr38e1xnz',
    '  000G 40R4 0M30 E209 185G R38E 1XNZ  ',
    'OOOG-40R4-0M30-E209-185G-R38E-1XNZ',  // O no lugar de 0
    '000G-40R4-0M30-E209-l85G-R38E-IXNZ',  // l e I no lugar de 1
    '000G\u201340R4\u20140M30-E209-185G-R38E-1XNZ',
  ]) {
    const parsed = await parseAccountKey(typed);
    assert.deepEqual([...(parsed.secret ?? [])], FIXED_SECRET, typed);
  }
  assert.equal(normalizeKey(' a-b–c—d o i l '), 'ABCD011');
});

test('recusa os mesmos erros que o app', async () => {
  const cases = {
    '': 'empty',
    ' - ': 'empty',
    '000G-40R4-0M30': 'length',
    '000G-40R4-0M30-E209-185G-R38E-1XNZ0': 'length',
    '000G-40R4-0M30-E209-185G-R38E-1XNU': 'character',
    '100G-40R4-0M30-E209-185G-R38E-1XNZ': 'checksum',
    '000G-40R4-0M30-E209-185G-R38E-1XZN': 'checksum',
  };
  for (const [typed, error] of Object.entries(cases)) {
    assert.equal((await parseAccountKey(typed)).error, error, typed);
  }
  assert.equal((await parseAccountKey(null)).error, 'empty');
});
