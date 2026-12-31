// Конфігуратор плагінів: показує файл JSON полями.
// Власний розбір замість JSON.parse, щоб не змінити того, чого не чіпали: порядок ключів,
// запис чисел (1.0 і 1 для плагіна різні) та довгі Steam ID, які не вміщаються в число JavaScript.

import { tr } from './i18n.js';

const TOKEN = /\s*(?:([{}[\],:])|("(?:[^"\\\u0000-\u001f]|\\(?:["\\/bfnrt]|u[0-9a-f]{4}))*")|(-?(?:0|[1-9]\d*)(?:\.\d+)?(?:e[+-]?\d+)?|true|false|null))/iy;

/** Вузол: { items: [{ key?, node }], list } або { raw }, де raw це запис значення у файлі. */
export function parse(text) {
  let at = 0;
  const fail = () => { throw new SyntaxError(String(text.slice(0, at + text.slice(at).search(/\S|$/)).split('\n').length)); };
  const next = () => {
    TOKEN.lastIndex = at;
    const m = TOKEN.exec(text) ?? fail();
    at = TOKEN.lastIndex;
    return m;
  };
  const value = m => {
    if (m[2] ?? m[3]) return { raw: m[2] ?? m[3] };
    if (m[1] !== '{' && m[1] !== '[') fail();
    const list = m[1] === '[', end = list ? ']' : '}', items = [];
    for (let t = next(); t[1] !== end || items.length; t = next()) {
      if (list) items.push({ node: value(t) });
      else {
        if (!t[2] || next()[1] !== ':') fail();
        items.push({ key: JSON.parse(t[2]), node: value(next()) });
      }
      const after = next()[1];
      if (after === end) break;
      if (after !== ',') fail();
    }
    return { items, list };
  };
  const root = value(next());
  if (text.slice(at).trim()) fail();
  return root;
}

export function stringify(node, pad = '') {
  if (!node.items) return node.raw;
  const [open, close] = node.list ? '[]' : '{}';
  if (!node.items.length) return open + close;
  const inner = pad + '  ';
  return `${open}\n${node.items.map(i => inner + (node.list ? '' : JSON.stringify(i.key) + ': ') + stringify(i.node, inner)).join(',\n')}\n${pad}${close}`;
}

export const kind = node => node.items ? (node.list ? 'list' : 'object') : node.raw[0] === '"' ? 'text' : node.raw === 'null' ? 'null' : /^[tf]/.test(node.raw) ? 'bool' : 'num';

/** Записує число так, як було: дробове лишається дробовим. */
export function numberRaw(old, value) {
  const v = /^-?(0|[1-9]\d*)(\.\d+)?(e[+-]?\d+)?$/i.test(value) ? value : String(Number(value));
  return /[.e]/i.test(old) && !/[.e]/i.test(v) ? v + '.0' : v;
}

const shape = node => node.items ? kind(node) + (node.list ? '' : node.items.map(i => i.key).join('\n')) : kind(node);
/**
 * Перелік на зразок «предмет: число», до якого можна додавати записи: усі записи однакові,
 * а їхні назви схожі на назви предметів або груп (x, y, z ні) чи всередині однакові набори полів.
 */
export const isMap = node => kind(node) === 'object' && node.items.length > 0
  && node.items.every(i => shape(i.node) === shape(node.items[0].node))
  && (node.items.every(i => /^[a-z0-9_.*:/-]+$/.test(i.key)) && node.items.some(i => i.key.length > 1 || i.key === '*')
    || node.items.length > 1 && kind(node.items[0].node) === 'object' && node.items[0].node.items.length > 1);

/** Назва запису в списку: його власне імʼя, якщо воно є. */
export function itemName(node, index) {
  const own = node.items?.find(i => /name|title|item|display/i.test(i.key ?? '') && kind(i.node) === 'text' && i.node.raw.length > 2);
  return own ? JSON.parse(own.node.raw) : `#${index + 1}`;
}

const count = node => node.items ? node.items.reduce((n, i) => n + count(i.node), 0) : 1;

/** Що відповідає пошуку. Якщо підходить назва цілого розділу, його поля окремо не перелічуються. */
export function* search(node, q, path = []) {
  for (const [n, i] of node.items.entries()) {
    const here = [...path, i.key ?? itemName(i.node, n)];
    if (here.at(-1).toLowerCase().includes(q) || kind(i.node) === 'text' && i.node.raw.toLowerCase().includes(q)) yield { path: here, node: i.node, key: i.key };
    else if (i.node.items) yield* search(i.node, q, here);
  }
}

/** Зразок для порожнього списку: запис із такого самого списку в іншому місці файлу. */
function sample(root, key) {
  for (const i of root.items ?? []) {
    if (i.key === key && i.node.list && i.node.items.length) return i.node.items[0].node;
    const found = i.node.items && sample(i.node, key);
    if (found) return found;
  }
  return null;
}

const LIMIT = 100;

/** Поля для розібраного файлу. h створює елементи, changed викликається після кожної зміни. */
export function form(h, root, changed) {
  const body = h('div', { class: 'config' });
  const filter = h('input', { type: 'search', placeholder: tr('Знайти налаштування'), 'aria-label': tr('Знайти налаштування'), oninput: draw,
    onkeydown: e => { if (e.key === 'Enter') e.preventDefault(); } });

  function control(node, label) {
    const type = kind(node);
    const props = { 'aria-label': label };
    const put = raw => { node.raw = raw; changed(); };
    if (type === 'bool') { const el = h('input', { ...props, type: 'checkbox', class: 'switch', role: 'switch', checked: node.raw === 'true', onchange: () => put(String(el.checked)) }); return el; }
    if (type === 'num' && node.raw.length < 16) {
      const old = node.raw;
      const el = h('input', { ...props, type: 'number', step: /[.e]/i.test(old) ? 'any' : 1, required: true, value: old, oninput: () => { if (el.validity.valid) put(numberRaw(old, el.value)); } });
      return el;
    }
    if (type === 'num') { const el = h('input', { ...props, type: 'text', inputMode: 'numeric', pattern: '-?[0-9]+(\\.[0-9]+)?', required: true, value: node.raw, oninput: () => { if (el.validity.valid) put(el.value); } }); return el; }
    const text = type === 'null' ? '' : JSON.parse(node.raw);
    const long = text.length > 60 || text.includes('\n');
    const el = h(long ? 'textarea' : 'input', { ...props, ...(long ? { rows: Math.min(8, text.split('\n').length + 1) } : { type: 'text' }), spellcheck: false, placeholder: tr('порожньо'), value: text,
      oninput: () => put(type === 'null' && !el.value ? 'null' : JSON.stringify(el.value)) });
    return el;
  }

  const removeButton = (label, remove) => remove && h('button', { type: 'button', class: 'link small danger', 'aria-label': tr`Видалити ${label}`, onclick: remove }, tr('Видалити'));

  function leaf(node, label, remove, hint) {
    const el = control(node, label);
    return h('div', { class: el.type === 'textarea' ? 'param wide' : 'param' }, h('div', {}, hint && h('div', { class: 'small dim' }, hint), h('b', {}, label)), h('div', { class: 'row' }, removeButton(label, remove), el));
  }

  function branch(node, label, remove, hint, key) {
    const size = h('span', { class: 'small dim' });
    const inside = h('div', { class: 'inside' });
    const recount = () => { size.textContent = node.items.length || tr('порожньо'); };
    const fill = () => { recount(); inside.replaceChildren(...rows(node, key)); };
    const el = h('details', { ontoggle: () => { if (el.open && !inside.childNodes.length) fill(); } }, h('summary', {}, hint && h('div', { class: 'small dim' }, hint), h('b', {}, label), ' ', size, removeButton(label, remove && (e => { e.preventDefault(); remove(); }))), inside);
    recount();
    return el;
  }

  /** Рядки вмісту вузла разом із кнопкою «Додати» для списків. */
  function rows(node, key) {
    const map = isMap(node);
    const make = i => {
      const label = i.key ?? itemName(i.node, node.items.indexOf(i));
      const remove = node.list || map ? () => { node.items.splice(node.items.indexOf(i), 1); el.remove(); changed(); } : null;
      const el = i.node.items ? branch(i.node, label, remove, '', i.key) : leaf(i.node, label, remove);
      return el;
    };
    const name = map && h('input', { type: 'text', placeholder: tr('Назва нового запису'), 'aria-label': tr('Назва нового запису'), spellcheck: false, onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); add(); } } });
    const pattern = node.items.at(-1)?.node;
    function add() {
      const item = { node: structuredClone(node.items.at(-1)?.node ?? pattern ?? sample(root, key) ?? { raw: '""' }) };
      if (map) {
        item.key = name.value.trim();
        if (!item.key || node.items.some(i => i.key === item.key)) return name.focus();
        name.value = '';
      }
      node.items.push(item);
      const el = make(item);
      box.before(el);
      if (el.tagName === 'DETAILS') el.open = true;
      el.querySelector('input, textarea')?.focus();
      changed();
    }
    const box = h('div', { class: 'row add-item' }, name, h('button', { type: 'button', title: tr('Новий запис буде копією останнього'), onclick: add }, tr('Додати')));
    return [...node.items.map(make), ...(node.list || map ? [box] : [])];
  }

  function draw() {
    const q = filter.value.trim().toLowerCase();
    if (!q) {
      const small = count(root) <= 60;
      const all = rows(root);
      if (small) for (const el of all) if (el.tagName === 'DETAILS') el.open = true;
      return body.replaceChildren(...all);
    }
    const found = [];
    let total = 0;
    for (const { path, node, key } of search(root, q)) {
      if (++total <= LIMIT) found.push((node.items ? branch : leaf)(node, path.at(-1), null, path.slice(0, -1).join(' → '), key));
    }
    if (total === 1 && found[0].tagName === 'DETAILS') found[0].open = true;
    if (!total) found.push(h('p', { class: 'dim' }, tr('Нічого не знайдено.')));
    if (total > LIMIT) found.push(h('p', { class: 'dim' }, tr`Показано ${LIMIT} з ${total}. Уточніть пошук.`));
    body.replaceChildren(...found);
  }

  draw();
  return { filter, body };
}
