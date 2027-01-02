import assert from 'node:assert/strict';
import { test } from 'node:test';
import { crop, groupOf, place } from '../../src/RustServerManager.Panel/wwwroot/map-preview.js';

const map = { size: 1000, pixels: 2000, monuments: [] };
const near = (a, b) => assert.ok(Math.abs(a - b) < 1e-9, `${a} != ${b}`);

test('центр і північний схід карти на картинці', () => {
  const c = place(map, { x: 0, z: 0 }), ne = place(map, { x: 500, z: 500 });
  near(c.x, 0.5); near(c.y, 0.5); near(ne.x, 0.75); near(ne.y, 0.25);
});

test('рамка вміщує вишку в морі, але не виходить за картинку', () => {
  near(crop(map), 0.55);
  near(crop({ ...map, monuments: [{ x: 700, z: 0 }] }), 0.75);
  near(crop({ ...map, monuments: [{ x: 3000, z: 0 }] }), 1);
});

test('групи памʼяток', () => {
  const a = 'assets/bundled/prefabs/autospawn/';
  for (const [type, prefab, group] of [['Town', 'monument/xlarge/launch_site_1', 'main'], ['Radtown', 'monument/small/sphere_tank', 'main'], ['Building', 'monument/offshore/oilrig_1', 'main'],
    ['Roadside', 'tunnel-entrance/entrance_bunker_a', 'tunnel'], ['Building', 'power substations/small/power_sub_small_1', 'power'], ['Lighthouse', 'monument/lighthouse/lighthouse', 'small'],
    ['Cave', 'monument/cave/cave_small_easy', 'cave'], ['Radtown', 'monument/swamp/swamp_c', 'nature']])
    assert.equal(groupOf({ type, prefab: `${a}${prefab}.prefab` }), group, prefab);
});
