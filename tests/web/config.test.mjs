import test from 'node:test';
import assert from 'node:assert/strict';

globalThis.localStorage ??= { getItem: () => null, setItem: () => {} };
const { parse, stringify, numberRaw, isMap, itemName, search } = await import('../../src/RustServerManager.Panel/wwwroot/config.js');

const SOURCE = `{
  "Radius": 1.0,
  "Owner": 76561198000000001,
  "10": "b",
  "2": "a\\u0041\\"",
  "Empty": {},
  "None": [],
  "Off": null,
  "Items": [
    {
      "name": "rifle.ak",
      "amount": -1.5e3
    }
  ]
}`;

test('збережений без змін файл лишається таким самим', () => assert.equal(stringify(parse(SOURCE)), SOURCE));

test('помилка називає рядок', () => {
  for (const [bad, line] of [['{\n"a": 1,\n}', '3'], ['{\n// ні\n"a": 1}', '2'], ['[1,]', '1'], ['{"a" 1}', '1'], ['{} x', '1'], ['01', '1'], ['', '1'], ['["\n"]', '1']])
    assert.throws(() => parse(bad), e => e instanceof SyntaxError && e.message === line, bad);
});

test('дробове число лишається дробовим', () => {
  assert.equal(numberRaw('1.0', '5'), '5.0');
  assert.equal(numberRaw('1', '5'), '5');
  assert.equal(numberRaw('1.0', '.5'), '0.5');
});

test('додавати записи можна до переліку, але не до налаштувань', () => {
  assert.equal(isMap(parse('{"wood": 10, "metal.refined": 5}')), true);
  assert.equal(isMap(parse('{"Radius": 10, "Cooldown": 5}')), false);
  assert.equal(isMap(parse('{"vip": {"Limit": 1}, "default": {"Limit": 2}}')), true);
  assert.equal(isMap(parse('{"x": 1, "y": 2, "z": 3}')), false);
  assert.equal(isMap(parse('{}')), false);
  assert.equal(isMap(parse('{"Gold Ore": {"Buy": 1, "Sell": 1}, "Wood": {"Buy": 2, "Sell": 1}}')), true);
  assert.equal(isMap(parse('{"Tool": {"*": 1.0}, "Crop": {"*": 1.0}}')), false);
});

test('запис списку має назву', () => {
  assert.equal(itemName(parse('{"Id": 1, "DisplayName": "VIP"}'), 0), 'VIP');
  assert.equal(itemName(parse('5'), 1), '#2');
});

test('пошук знаходить розділ, поле і текст', () => {
  const root = parse('{"Rifles": {"Rifle price": 1}, "List": [{"name": "rifle.ak", "Price": 2}], "Other": {"Title": "Bolt rifle", "Price": 3}}');
  assert.deepEqual([...search(root, 'rifle')].map(f => f.path.join('/')), ['Rifles', 'List/rifle.ak', 'Other/Title']);
});
