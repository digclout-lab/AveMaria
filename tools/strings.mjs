// Збирає всі тексти панелі для перекладу.
// node tools/strings.mjs            перевіряє, чи є переклад кожного тексту
// node tools/strings.mjs export f   записує тексти у файл для DeepL
// node tools/strings.mjs import de f  зберігає перекладений файл як lang/de.json
import fs from 'node:fs';
import { fileURLToPath } from 'node:url';

const src = fileURLToPath(new URL('../src/RustServerManager.Panel/', import.meta.url));
const CYRILLIC = /[а-яіїєґ]/i;
const unescape = s => s.replace(/\\(["'`\\n])/g, (_, c) => c === 'n' ? '\n' : c);

/** Читає вміст рядка від i до лапки, вставки {…} замінює на {0}, {1} … */
function read(s, i, quote, open) {
  let text = '', n = 0;
  for (; s[i] !== quote; i++) {
    if (s[i] === '\\') { text += s[i] + s[++i]; continue; }
    if (open && s.startsWith(open, i)) {
      let depth = 1;
      for (i += open.length; depth; i++) {
        if (s[i] === '"' || s[i] === "'" || s[i] === '`') { const q = s[i]; for (i++; s[i] !== q; i++) if (s[i] === '\\') i++; }
        else if (s[i] === '{') depth++;
        else if (s[i] === '}') depth--;
      }
      i--;
      text += `{${n++}}`;
    } else text += s[i];
  }
  return unescape(text);
}

export function keys() {
  const found = new Set();
  for (const f of fs.readdirSync(src + 'wwwroot').filter(f => f.endsWith('.js') && f !== 'i18n.js')) {
    const s = fs.readFileSync(`${src}wwwroot/${f}`, 'utf8');
    for (const m of s.matchAll(/\btr(?:\('|`)/g)) found.add(read(s, m.index + m[0].length, m[0].at(-1), m[0].at(-1) === '`' ? '${' : null));
  }
  for (const f of fs.readdirSync(src).filter(f => f.endsWith('.cs'))) {
    const s = fs.readFileSync(src + f, 'utf8').replace(/^\s*\/\/.*$/gm, '');
    for (const m of s.matchAll(/(?<!\\)(\$?)"/g)) {
      const line = s.slice(s.lastIndexOf('\n', m.index) + 1, m.index);
      if (/LogError|ShowError|InvalidDataException/.test(line)) continue; // видно лише в журналі
      const text = s.slice(m.index + m[0].length).match(/^(?:[^"\\\n]|\\.)*"/) && read(s, m.index + m[0].length, '"', m[1] ? '{' : null);
      // «Назва: повідомлення» перекладається двома частинами.
      if (text && /^[^);,]*[а-яіїєґ]/i.test(text)) found.add(text.replace(/^\{0\}: (.*)$/s, (_, rest) => rest.replace(/\{(\d+)\}/g, (_, d) => `{${d - 1}}`)));
    }
  }
  return [...found].filter(k => CYRILLIC.test(k));
}

const holes = s => (s.match(/\{\d+\}/g) ?? []).sort().join();
export function problems(code) {
  const dict = JSON.parse(fs.readFileSync(`${src}wwwroot/lang/${code}.json`, 'utf8'));
  return keys().flatMap(k => !dict[k] ? [`${code}: немає «${k}»`] : holes(k) !== holes(dict[k]) ? [`${code}: інші вставки «${k}» → «${dict[k]}»`] : []);
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
  const [mode, a, b] = process.argv.slice(2);
  if (mode === 'export') fs.writeFileSync(a, JSON.stringify(Object.fromEntries(keys().map((k, i) => [`s${i}`, k])), null, 1));
  else if (mode === 'import') {
    const t = JSON.parse(fs.readFileSync(b, 'utf8'));
    fs.mkdirSync(`${src}wwwroot/lang`, { recursive: true });
    fs.writeFileSync(`${src}wwwroot/lang/${a}.json`, JSON.stringify(Object.fromEntries(keys().map((k, i) => [k, t[`s${i}`]])), null, 1) + '\n');
  }
  else for (const f of fs.readdirSync(`${src}wwwroot/lang`)) console.log(f, problems(f.slice(0, -5)));
}
