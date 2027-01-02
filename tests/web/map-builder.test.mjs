import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.localStorage ??= { getItem: () => null, setItem: () => {} };
const { percents, rebalance, groups, countOf, setCount, setSwitch } = await import('../../src/RustServerManager.Panel/wwwroot/map-builder.js');
const sum = v => v.reduce((a, b) => a + b, 0);
const find = path => groups().flatMap(([, items]) => items).find(i => i.path === path);

test('частки завжди дають 100', () => {
  assert.deepEqual(percents([.4, .15, .15, .3]), [40, 15, 15, 30]);
  assert.deepEqual(percents([0, 0, 0]), [34, 33, 33]);
  let v = [40, 15, 15, 30];
  for (let n = 0; n < 2000; n++) {
    const i = n % 4, to = (n * 37) % 101;
    v = rebalance(v, i, to);
    assert.equal(sum(v), 100);
    assert.equal(v[i], to);
    assert.ok(v.every(x => x >= 0 && Number.isInteger(x)));
  }
  assert.deepEqual(rebalance([40, 20, 20, 20], 0, 70), [70, 10, 10, 10]);
  assert.deepEqual(rebalance([100, 0, 0], 0, 40), [40, 30, 30]);
});

test('кількість: звичайна не записується, нуль забороняє', () => {
  const harbor = find('monument/harbor/harbor_');
  let c = setCount({ PrefabBlacklist: ['чуже/'] }, harbor, 3000, 4);
  assert.deepEqual(c, { PrefabBlacklist: ['чуже/'], MonumentCounts: { [harbor.path]: 4 } });
  c = setCount(c, harbor, 3000, 0);
  assert.equal(countOf(c, harbor, 3000), 0);
  assert.equal(c.MonumentCounts, undefined);
  c = setCount(c, harbor, 3000, 2);
  assert.deepEqual(c, { PrefabBlacklist: ['чуже/'] });
});

test('лабораторії й метро міняють і свій перемикач', () => {
  const lab = find('monument/underwater_lab/'), entrance = find('tunnel-entrance/');
  assert.equal(setCount({}, lab, 3000, 0).UnderwaterLabs, false);
  assert.equal(setCount({ UnderwaterLabs: false }, lab, 3000, 2).UnderwaterLabs, true);
  const off = setSwitch({}, 'BelowGroundRails', false);
  assert.equal(countOf(off, entrance, 3000), 0);
  assert.equal(countOf(setSwitch(off, 'BelowGroundRails', true), entrance, 3000), 8);
  assert.equal(setCount(off, entrance, 3000, 3).BelowGroundRails, true);
});

test('шлях однієї памʼятки не зачіпає інших', () => {
  const paths = groups().flatMap(([, items]) => items.map(i => i.path));
  assert.equal(new Set(paths).size, paths.length);
  for (const a of paths) for (const b of paths) assert.ok(a === b || !a.includes(b), `${a} / ${b}`);
});
