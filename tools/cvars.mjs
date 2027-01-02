// Оновлює перелік усіх параметрів гри для рівня «Профі» в server.cfg.
// 1. На сервері з чистими налаштуваннями виконати в консолі «find .» і зберегти відповідь у файл.
// 2. node tools/cvars.mjs find.txt    оновлює cvars.json і показує описи без перекладу
// node tools/cvars.mjs                лише показує, які описи ще без перекладу і які рядки перекладу зайві
//
// Переклад описів: wwwroot/cvars.<мова>.json, { "англійський опис": "переклад" }. Нова мова: створити файл із {}.
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';
import { MANAGED } from '../src/RustServerManager.Panel/wwwroot/cfg.js';

// Значення, які гра створює сама для кожного сервера або які не можна змінити.
const SKIP = /^(server\.(anticheat(id|key|token)|server_id|savecachesize|rust_relay_send_queue)|app\.serverid|env\.(time|day|month|year)|weather\.rain_grace_active)$/;

const www = fileURLToPath(new URL('../src/RustServerManager.Panel/wwwroot/', import.meta.url));
export const read = name => JSON.parse(fs.readFileSync(www + name, 'utf8'));
export const languages = () => fs.readdirSync(www).map(f => f.match(/^cvars\.(\w+)\.json$/)?.[1]).filter(Boolean);

function update(file) {
  const text = fs.readFileSync(file, 'utf8').replace(/\r/g, '').split('\nCommands:')[0];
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
  fs.writeFileSync(www + 'cvars.json', '[\n' + out.map(x => JSON.stringify(x)).join(',\n') + '\n]\n');
  console.log(out.length);
}

// 9pm у перекладі стає 21:00, тому порівнюємо набір чисел у 24-годинному часі.
const numbers = text => [...new Set(text.replace(/(\d+)(:\d+)?pm/g, (_, h, m) => `${+h + 12}${m ?? ''}`).replace(/:00\b/g, '').match(/\d+(?:\.\d+)?/g)?.map(Number))].sort((a, b) => a - b).join(' ');
/** Назви параметрів і команд: server.pve, raid_window, idleKick, посилання. */
const names = text => text.match(/https?:\S+|\b[a-zA-Z]\w*(?:[._][a-zA-Z]\w+)+|\b[a-z]+[A-Z]\w*/g) ?? [];

/** Описи без перекладу, зайві переклади і ті, де змінилися числа чи назви. */
export function check(code) {
  const all = new Map(); // опис → параметри з ним
  for (const [key, , text] of read('cvars.json')) if (text) all.set(text, [...all.get(text) ?? [], key]);
  const dict = read(`cvars.${code}.json`);
  return {
    missing: [...all].filter(([text]) => !dict[text]?.trim()).map(([text, keys]) => `${keys.join(', ')}: ${text}`),
    extra: Object.keys(dict).filter(text => !all.has(text)),
    broken: Object.entries(dict).filter(([text, t]) => numbers(text) !== numbers(t) || names(text).some(n => !t.includes(n))).map(([text, t]) => `${text} → ${t}`),
  };
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  if (process.argv[2]) update(process.argv[2]);
  for (const code of languages()) {
    const { missing, extra, broken } = check(code);
    console.log(`cvars.${code}.json: без перекладу ${missing.length}, зайвих ${extra.length}, змінено числа чи назви ${broken.length}`);
    for (const [title, list] of [['без перекладу', missing], ['зайвий', extra], ['числа чи назви', broken]]) for (const x of list) console.log(`  ${title}: ${x}`);
  }
}
