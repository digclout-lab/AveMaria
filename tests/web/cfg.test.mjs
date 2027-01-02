// Запуск: node --test tests/web/cfg.test.mjs
import test from 'node:test';
import assert from 'node:assert/strict';
import { GROUPS, KNOWN, forSearch, fromGame, get, isOn, matches, parse, set, splitTags, stringify, toggleTag } from '../../src/RustServerManager.Panel/wwwroot/cfg.js';
import { check, languages, read } from '../../tools/cvars.mjs';

test('читає файл так само, як Rust', () => {
  const l = parse('# decay.scale 7\r\n// craft.instant true\ndecay.scale 0.5 // half\nserver.motd "Hi // there"\nSERVER.PVE 1\nbear.population 3\nbear.population 4\nserver.url hello world\n  fps.limit   100\nchat.enabled');
  assert.equal(get(l, 'decay.scale'), '0.5');
  assert.equal(get(l, 'craft.instant'), undefined);
  assert.equal(get(l, 'server.motd'), 'Hi // there');
  assert.ok(isOn(get(l, 'server.pve')));
  assert.equal(get(l, 'bear.population'), '4');
  assert.equal(get(l, 'server.url'), 'hello');
  assert.equal(get(l, 'fps.limit'), '100');
  assert.equal(get(l, 'chat.enabled'), '');
  assert.ok(!isOn('on') && isOn('yes'));
});

test('зміна не чіпає коментарі, команди й чужі рядки', () => {
  const src = '// мій сервер\n\noxide.grant group default kits.use\noxide.grant group vip kits.vip\nbear.population 3\nbear.population 4\npve true\n';
  let l = parse(src);
  assert.deepEqual(l.filter(x => x.name === 'oxide.grant').map(x => x.single), [false, false]);
  l = set(set(l, 'bear.population', '5'), 'server.motd', 'Привіт, світе');
  assert.equal(stringify(l), '// мій сервер\r\n\r\noxide.grant group default kits.use\r\noxide.grant group vip kits.vip\r\nbear.population 5\r\npve true\r\nserver.motd "Привіт, світе"\r\n');
  assert.equal(stringify(parse('')), '');
  assert.equal(stringify(set([], 'server.url', '')), 'server.url ""\r\n');
});

test('опис параметрів без повторів', () => {
  assert.equal(KNOWN.size, GROUPS.flatMap(g => g.items).length);
  for (const i of GROUPS.flatMap(g => g.items)) assert.equal(i.key, i.key.toLowerCase());
});

test('теги: один із групи, чужі не губляться', () => {
  assert.deepEqual(splitTags(' Monthly, eu,,mytag,monthly'), ['monthly', 'EU', 'mytag']);
  assert.equal(toggleTag('monthly,EU,mytag', 'weekly', true), 'EU,mytag,weekly');
  assert.equal(toggleTag('pve', 'roleplay', true), 'pve,roleplay');
  assert.equal(toggleTag('monthly,pve', 'monthly', false), 'pve');
  assert.equal(toggleTag('pve', 'pve', false), '');
  assert.equal(get(set([], 'server.tags', 'weekly,EU'), 'server.tags'), 'weekly,EU');
});

test('переклади описів гри: без порожніх, числа й назви параметрів збережено', () => {
  assert.ok(languages().includes('uk'));
  for (const code of languages()) {
    assert.ok(Object.values(read(`cvars.${code}.json`)).every(t => t.trim()), code);
    // Нові описи без перекладу після оновлення гри не помилка: сторінка покаже англійську, а перелік дає node tools/cvars.mjs.
    assert.deepEqual(check(code).broken, [], code);
  }
});

test('пошук параметра гри за назвою, українським і англійським описом', () => {
  const row = read('cvars.json').find(([key]) => key === 'decay.debug');
  const item = fromGame(row, read('cvars.uk.json'));
  assert.match(item.hint, /руйнування/);
  assert.equal(item.original, row[2]);
  for (const q of ['decay.debug', 'Руйнування', 'which entities', "об'єкти"]) assert.ok(matches(item, forSearch(q)), q);
  assert.ok(!matches(item, forSearch('вертоліт')));
  // Змінений у грі опис без перекладу лишається англійським.
  const fresh = fromGame(['decay.debug', 'false', 'New text'], read('cvars.uk.json'));
  assert.deepEqual([fresh.hint, fresh.original], ['New text', undefined]);
});
