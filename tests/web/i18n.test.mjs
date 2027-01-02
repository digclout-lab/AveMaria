import test from 'node:test';
import assert from 'node:assert/strict';
import { existsSync, readFileSync } from 'node:fs';
import { LANGS, pickLang, trServer } from '../../src/RustServerManager.Panel/wwwroot/i18n.js';
import { problems } from '../../tools/strings.mjs';

const root = new URL('../../src/RustServerManager.Panel/wwwroot/', import.meta.url);
const table = code => JSON.parse(readFileSync(new URL(`lang/${code}.json`, root), 'utf8'));

test('кожна мова має прапор, а переклад повний і зберігає місця для значень', () => {
  for (const code of Object.keys(LANGS)) {
    assert.ok(existsSync(new URL(`flags/${code}.svg`, root)), code);
    if (code !== 'uk') assert.deepEqual(problems(code), [], code);
  }
});

test('у перекладах не лишилося українського тексту', () => {
  for (const code of Object.keys(LANGS).filter(c => c !== 'uk'))
    for (const [key, text] of Object.entries(table(code))) assert.doesNotMatch(text, /[а-яіїєґ]/i, `${code}: ${key}`);
});

test('повідомлення сервера перекладаються разом зі значеннями', () => {
  const en = table('en');
  const cases = {
    'Встановлення Rust…': 'Installing Rust…',
    'Завантаження Rust: 45%': 'Downloading Rust: 45%',
    'Порт гри: 28015 уже зайнятий сервером «Мій сервер».': 'Game port: 28015 is already used by the server "Мій сервер".',
    'Сервер несподівано завершився, код 1.': 'The server exited unexpectedly, code 1.',
    'Перезапуск через 10 с.': 'Restarting in 10 s.',
    'Seed: не більше 5 символів.': 'Seed: no more than 5 characters.',
    'Loaded plugin Kits': 'Loaded plugin Kits',
  };
  for (const [from, to] of Object.entries(cases)) assert.equal(trServer(from, en), to);
});

test('без вибору користувача береться мова браузера, а невідома замінюється англійською', () => {
  assert.equal(pickLang(['uk-UA', 'en']), 'uk');
  assert.equal(pickLang(['ja', 'DE-at', 'en']), 'de');
  assert.equal(pickLang(['ja-JP']), 'en');
  assert.equal(pickLang([]), 'en');
});
