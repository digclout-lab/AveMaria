import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.localStorage ??= { getItem: () => null, setItem: () => {} };
const { byPlugin, inherited } = await import('../../src/RustServerManager.Panel/wwwroot/permissions.js');

test('дозволи згруповано за плагінами, uMod останній', () => {
  const plugins = byPlugin(['oxide.grant', 'Vanish.allow', 'kits.use', 'kits.admin'], ['KITS.use', 'old.use'], { kits: 'Rust Kits' });
  assert.deepEqual(plugins.map(p => [p.title, p.permissions]), [
    ['old', ['old.use']], ['Rust Kits', ['kits.use', 'kits.admin']], ['Vanish', ['Vanish.allow']], ['uMod', ['oxide.grant']]]);
});

test('дозволи батьківських груп, навіть якщо групи замкнено в коло', () => {
  const groups = [{ name: 'default', parent: 'vip', permissions: ['a.use'] }, { name: 'vip', parent: 'Default', permissions: ['A.use', 'b.use'] }];
  assert.deepEqual([...inherited(groups, ['vip'])], [['a.use', 'vip'], ['b.use', 'vip']]);
  assert.deepEqual([...inherited(groups, ['немає'])], []);
});
