// Спільні частини інтерфейсу. Їх використовують app.js і сторінки окремих можливостей.
import { icon } from './charts.js';
import { lang, tr, trServer } from './i18n.js';

/** Звʼязок із каркасом сторінки. Функції підставляє app.js. */
export const ui = {
  refresh: async () => {},   // оновлює дані й сторінку
  signIn: () => {},          // показує вхід
  overview: () => null,      // останній /api/overview
  server: () => null,        // свіжі дані відкритого сервера
  user: null,                // { name, role } того, хто увійшов
  onTick: () => {},          // onTick(fn): fn викликається після кожного оновлення даних, доки відкрита вкладка
  onLeave: () => {},         // onLeave(fn): fn викликається, коли людина йде з вкладки
};

export function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v === undefined || v === null || v === false) continue;
    if (k === 'class') el.className = v;
    else if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k in el && !k.startsWith('aria')) el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  el.append(...children.flat().filter(c => c !== null && c !== undefined && c !== false));
  return el;
}

export async function api(method, path, body) {
  const raw = body instanceof Blob;
  let res;
  try {
    res = await fetch('/api' + path, {
      method,
      headers: { 'X-Panel': '1', ...(body !== undefined && !raw ? { 'Content-Type': 'application/json' } : {}) },
      body: body === undefined ? undefined : raw ? body : JSON.stringify(body),
    });
  } catch { throw new Error(tr('Панель не відповідає. Перевірте, чи запущено RustServerManagerPRO.exe.')); }
  if (res.status === 401) { ui.signIn(); throw new Error(tr('Увійдіть ще раз.')); }
  const text = await res.text();
  const json = text ? JSON.parse(text) : null;
  if (!res.ok) throw new Error(trServer(json?.error) ?? tr`Помилка панелі (${res.status}). Подробиці у файлі panel.log у теці data.`);
  return json;
}

export function toast(text, bad = false) {
  const el = h('div', { class: bad ? 'bad' : '' }, text);
  document.getElementById('toast').append(el);
  setTimeout(() => el.remove(), bad ? 8000 : 3500);
}

/** Виконує дію кнопки: блокує її, показує помилку, оновлює дані. */
export async function run(button, action, done) {
  if (button) button.disabled = true;
  try {
    const result = await action();
    if (done) toast(done);
    return result ?? true;
  } catch (e) { toast(e.message, true); return null; }
  finally { if (button) button.disabled = false; ui.refresh().catch(() => {}); }
}
export const act = (label, cls, action, done, glyph) => h('button', { type: 'button', class: cls, onclick: e => run(e.currentTarget, action, done) }, glyph && icon(glyph), label);
export const card = (...content) => h('section', { class: 'card stack' }, content);

export const gb = mb => (mb / 1024).toLocaleString(lang, { maximumFractionDigits: 1 });
export const isLive = s => ['starting', 'running', 'stopping'].includes(s.state);

export function openDialog(...content) {
  const d = h('dialog', { onclose: () => d.remove() }, content);
  document.body.append(d);
  d.showModal();
  return d;
}
