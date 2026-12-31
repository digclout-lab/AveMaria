// Оновлює перелік усіх параметрів гри для рівня «Профі» в server.cfg.
// 1. На сервері з чистими налаштуваннями виконати в консолі «find .» і зберегти відповідь у файл.
// 2. node tools/cvars.mjs find.txt
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { MANAGED } from '../src/AveMaria.Panel/wwwroot/cfg.js';

// Значення, які гра створює сама для кожного сервера або які не можна змінити.
const SKIP = /^(server\.(anticheat(id|key|token)|server_id|savecachesize|rust_relay_send_queue)|app\.serverid|env\.(time|day|month|year)|weather\.rain_grace_active)$/;

const text = fs.readFileSync(process.argv[2], 'utf8').replace(/\r/g, '').split('\nCommands:')[0];
const out = [];
for (const line of text.split('\n').slice(1)) {
  const m = line.match(/^ ([a-z_]\w*(?:\.\w+)+)\s+(.*)$/i);
  if (!m || MANAGED.has(m[1]) || SKIP.test(m[1]) || /Read-only/.test(m[2])) continue;
  // Значення стоїть в останніх дужках і саме може містити дужки.
  const rest = m[2].trimEnd();
  let at = rest.length - 1;
  for (let depth = 0; at >= 0; at--) {
    if (rest[at] === ')') depth++;
    else if (rest[at] === '(' && --depth === 0) break;
  }
  const value = rest.slice(at + 1, -1);
  out.push([m[1].toLowerCase(), /^(True|False)$/.test(value) ? value.toLowerCase() : value, rest.slice(0, at).replace('(Generated)', '').trim()]);
}
out.sort((a, b) => a[0] < b[0] ? -1 : 1);
fs.writeFileSync(fileURLToPath(new URL('../src/AveMaria.Panel/wwwroot/cvars.json', import.meta.url)), '[\n' + out.map(x => JSON.stringify(x)).join(',\n') + '\n]\n');
console.log(out.length);
