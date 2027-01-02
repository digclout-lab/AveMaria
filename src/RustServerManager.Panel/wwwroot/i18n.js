// Мови інтерфейсу. Ключ перекладу: сам український текст, {0} {1} … це місця для значень.
// Переклади в lang/*.json створено через DeepL. Як оновити: tools/strings.mjs.

export const LANGS = { uk: 'Українська', en: 'English', pl: 'Polski', de: 'Deutsch', fr: 'Français', es: 'Español', it: 'Italiano', cs: 'Čeština', ro: 'Română', tr: 'Türkçe' };

const stored = globalThis.localStorage?.getItem('lang');
/** Перша мова браузера, яку панель знає, інакше англійська. */
export const pickLang = languages => languages.map(l => l.slice(0, 2).toLowerCase()).find(l => LANGS[l]) ?? 'en';
export const lang = LANGS[stored] ? stored : globalThis.document ? pickLang(navigator.languages) : 'uk';
let dict = {};
if (lang !== 'uk') {
  try { dict = await (await fetch(`lang/${lang}.json`)).json(); } catch { /* лишається українська */ }
}
if (globalThis.document) document.documentElement.lang = lang;

export function setLang(code) {
  localStorage.setItem('lang', code);
  location.reload();
}

const fill = (template, values) => template.replace(/\{(\d+)\}/g, (_, i) => values[i]);

/** tr('Текст') або tr`Текст ${значення}`. */
export function tr(text, ...values) {
  if (typeof text === 'string') return dict[text] ?? text;
  const key = text.reduce((all, part, i) => `${all}{${i - 1}}${part}`);
  return fill(dict[key] ?? key, values);
}

let patterns;
/** Перекладає готове повідомлення сервера: шукає шаблон, за яким його складено. */
export function trServer(text, table = dict) {
  if (!text || !/[а-яіїєґ]/i.test(text)) return text;
  if (table[text]) return table[text];
  if (text.endsWith('…') && table[text.slice(0, -1)]) return table[text.slice(0, -1)] + '…';
  if (patterns?.table !== table) {
    patterns = Object.keys(table).filter(k => /\{\d+\}/.test(k)).sort((a, b) => b.length - a.length)
      .map(k => [new RegExp('^' + k.replace(/[.*+?^$()|[\]\\]/g, '\\$&').replace(/\{\d+\}/g, '(.+?)') + '$', 's'), table[k]]);
    patterns.table = table;
  }
  for (const [pattern, translation] of patterns) {
    const m = text.match(pattern);
    if (m) return fill(translation, m.slice(1).map(v => trServer(v, table)));
  }
  const at = text.indexOf(': ');
  const prefix = text.slice(0, at), known = table[prefix] ?? (/[а-яіїєґ]/i.test(prefix) ? null : prefix);
  if (at > 0 && known) return `${known}: ${trServer(text.slice(at + 2), table)}`;
  return text;
}
