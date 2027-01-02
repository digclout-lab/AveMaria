import * as cfg from './cfg.js';
import * as config from './config.js';
import { LANGS, lang, setLang, tr, trServer } from './i18n.js';
import { areaChart, donut, gauge, icon, led, spark } from './charts.js';
import { act, api, card, gb, h, isLive, openDialog, run, toast, ui } from './ui.js';
import { changeOwnPassword, drawAccess } from './access.js';
import { drawAutomation } from './automation.js';
import { drawBackups } from './backups.js';
import { drawMap } from './map.js';
import { drawPermissions } from './permissions.js';
import { drawPlayers } from './players.js';

const root = document.getElementById('app');
const STATES = {
  notInstalled: tr('Не встановлено'), installing: tr('Встановлюється'), stopped: tr('Зупинено'),
  starting: tr('Запускається'), running: tr('Працює'), stopping: tr('Зупиняється'),
};
const TABS = {
  console: tr('Консоль'), players: tr('Гравці'), map: tr('Карта'), settings: tr('Налаштування'), cfg: 'server.cfg', mods: tr('Моди'), plugins: tr('Плагіни'),
  permissions: tr('Права'), backups: tr('Копії'), automation: tr('Автоматика'),
};
/** Модератор бачить лише ці вкладки. Решту запитів йому однаково заборонить сервер. */
const MODERATOR_TABS = ['console', 'players'];
const isAdmin = () => ui.user?.role === 'admin';
const mayOpen = tab => isAdmin() || MODERATOR_TABS.includes(tab);
/** Права uMod потрібні лише серверу з uMod. */
const tabsOf = s => Object.entries(TABS).filter(([k]) => mayOpen(k) && (k !== 'permissions' || s.oxideVersion));
const LEVELS = { 'Procedural Map': tr('Процедурна'), CraggyIsland: 'Craggy Island' };

let data = null;      // останній /api/overview
let shell = null;     // постійні вузли сторінки
let view = '';        // що зараз намальовано в <main>
let cleanup = null;   // закриває консоль при переході
let update = null;    // останній /api/update
let checkedAt = 0;

// ---- Допоміжне ----

const brand = () => h('div', { class: 'brand' }, h('img', { src: 'icon.svg', alt: '' }), 'Rust Server Manager PRO');

const route = () => { const [id, tab] = location.hash.replace(/^#\/?/, '').split('/'); return { id, tab: TABS[tab] && mayOpen(tab) ? tab : 'console' }; };
const go = (id, tab = 'console') => { location.hash = tab ? `#/${id}/${tab}` : `#/${id}`; };
const current = () => data?.servers.find(s => s.id === route().id);

const flag = code => h('img', { class: 'flag', src: `flags/${code}.svg`, alt: '' });
const langButton = () => h('button', { type: 'button', class: 'item-link lang', 'aria-label': `${tr('Мова')}: ${LANGS[lang]}`, onclick: chooseLang }, flag(lang), LANGS[lang]);

function chooseLang() {
  const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr('Мова')),
    h('div', { class: 'langs' }, Object.entries(LANGS).map(([code, name]) =>
      h('button', { type: 'button', lang: code, 'aria-pressed': String(code === lang), onclick: () => code === lang ? d.close() : setLang(code) }, flag(code), name))),
    h('div', {}, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
}

// ---- Вхід ----

/** Дізнається, хто увійшов, і показує панель або вхід. */
async function enter() {
  const session = await api('GET', '/session');
  if (!session.signedIn) return showGate(session);
  ui.user = { name: session.name, role: session.role };
  await refresh();
}

async function showGate(session) {
  // Наступним може ввійти інший користувач, тому від попереднього нічого не лишаємо.
  shell = null; view = ''; cleanup?.(); cleanup = null; data = null; update = null; checkedAt = 0; ui.user = null;
  document.querySelectorAll('dialog').forEach(d => d.close());
  const { configured, local, askName } = session ?? await api('GET', '/session');
  if (!configured && !local) {
    root.replaceChildren(h('div', { class: 'gate' }, h('div', { class: 'card stack' }, brand(), h('p', {}, tr('Спершу створіть пароль на ПК, де працює панель.')), langButton())));
    return;
  }
  const name = askName && configured && h('input', { type: 'text', required: true, maxLength: 32, autocomplete: 'username', autocapitalize: 'none', spellcheck: false });
  const message = h('p', { class: 'error', role: 'alert', hidden: true });
  const input = h('input', { type: 'password', required: true, minLength: configured ? 0 : 8, autocomplete: configured ? 'current-password' : 'new-password' });
  const button = h('button', { class: 'primary' }, configured ? tr('Увійти') : tr('Створити пароль'));
  root.replaceChildren(h('div', { class: 'gate' },
    h('form', {
      class: 'card',
      async onsubmit(e) {
        e.preventDefault();
        button.disabled = true;
        try { await api('POST', configured ? '/login' : '/setup', { name: name ? name.value : null, password: input.value }); await enter(); }
        catch (err) { message.textContent = err.message; message.hidden = false; input.select(); }
        finally { button.disabled = false; }
      },
    },
    brand(),
    h('p', { class: 'dim' }, configured ? tr('Керування серверами Rust на цьому ПК.') : tr('Створіть пароль для панелі. Його потрібно буде вводити під час входу.')),
    name && h('label', { class: 'field' }, h('span', {}, tr('Імʼя')), name),
    h('label', { class: 'field' }, h('span', {}, tr('Пароль')), input, configured ? null : h('span', { class: 'small dim' }, tr('Щонайменше 8 символів'))),
    message, button, langButton())));
  (name || input).focus();
}

// ---- Каркас ----

function buildShell() {
  shell = { nav: h('nav', { class: 'side', 'aria-label': tr('Меню') }), main: h('main') };
  root.replaceChildren(h('div', { class: 'frame' }, shell.nav, shell.main));
}

/** Перемальовує вузол лише тоді, коли дані змінилися, і зберігає фокус. */
function patch(node, value, build) {
  const key = JSON.stringify(value);
  if (node.dataset.key === key) return;
  node.dataset.key = key;
  const active = node.contains(document.activeElement) ? document.activeElement.textContent : null;
  node.replaceChildren(...[build()].flat().filter(Boolean));
  if (active) [...node.querySelectorAll('button, a')].find(b => b.textContent === active)?.focus();
}

const stateText = s => trServer(s.activity) ?? (s.restartPending ? tr('Збій, чекає на перезапуск') : STATES[s.state]);
const badge = s => h('span', { class: 'badge ' + (s.restartPending ? 'bad' : s.state === 'running' ? 'ok' : ['installing', 'starting', 'stopping'].includes(s.state) ? 'warn' : '') }, stateText(s));

function renderNav() {
  const { id, tab } = route();
  const link = (href, current, ...content) => h('a', { href, 'aria-current': current ? 'page' : null }, content);
  const admin = isAdmin();
  // На телефоні меню згорнуте, доки його не відкрили.
  const menu = () => h('button', { type: 'button', class: 'menu', 'aria-expanded': String(shell.nav.classList.contains('open')), onclick: e => e.currentTarget.setAttribute('aria-expanded', String(shell.nav.classList.toggle('open'))) }, tr('Меню'));
  patch(shell.nav, [id, tab, ui.user, update, data.servers.map(s => [s.id, s.settings.name, s.color, s.state, s.players])], () => [
    h('div', { class: 'brand' }, ...brand().childNodes, menu()),
    link('#/', !id, icon('overview'), tr('Огляд')),
    admin && link('#/new', id === 'new', icon('add'), tr('Новий сервер')),
    admin && link('#/access', id === 'access', icon('access'), tr('Доступ')),
    data.servers.length ? h('div', { class: 'group' }, tr('Сервери')) : null,
    ...data.servers.map(s => link(`#/${s.id}/${current() ? tab : 'console'}`, s.id === id,
      h('span', { class: `chip tone${s.color}` }), h('span', { class: 'name' }, s.settings.name),
      h('small', {}, s.state === 'running' ? `${s.players}/${s.settings.maxPlayers}` : isLive(s) || s.state === 'installing' ? '…' : tr('вимк.')))),
    h('div', { class: 'foot' },
      update?.available && h('button', { class: 'primary', onclick: showUpdate }, icon('update'), tr`Оновити до ${update.latest}`),
      langButton(), !admin && h('button', { class: 'item-link', onclick: changeOwnPassword }, icon('access'), tr('Змінити пароль')),
      h('button', { class: 'item-link', title: ui.user.name, onclick: async () => { await api('POST', '/logout'); showGate(); } }, icon('exit'), tr('Вийти')),
      admin && h('button', { class: 'item-link', onclick: confirmClose }, icon('stop'), tr('Закрити панель')),
      update && h('button', { class: 'item-link small dim', title: tr('Перевірити оновлення'), onclick: e => run(e.currentTarget, async () => { await checkUpdate(true); showUpdate(); }) }, tr`Версія ${update.current}`)),
  ]);
}

// ---- Оновлення й закриття панелі ----

async function checkUpdate(fresh) {
  update = await api('GET', '/update' + (fresh ? '?fresh=true' : ''));
  if (shell) renderNav();
}

function showUpdate() {
  const d = openDialog(h('div', { class: 'stack' },
    h('h3', {}, update.available ? tr`Версія ${update.latest}` : tr('Оновлення панелі')),
    h('p', {}, update.available ? tr`Зараз встановлено ${update.current}. Панель перезапуститься, сервери Rust працюватимуть далі.`
      : update.latest ? tr`Встановлено ${update.current}. Це остання версія.` : tr('Ця збірка панелі не оновлюється сама.')),
    update.available && update.notes && h('pre', { class: 'notes' }, update.notes),
    update.failed && h('p', { class: 'notice bad' }, tr`Минуле оновлення не вдалося, повернуто попередню версію: ${update.failed}`),
    h('div', { class: 'row' },
      update.available && act(tr('Оновити'), 'primary', async () => { await api('POST', '/update'); waitForUpdate(d); }, null, 'update'),
      update.page?.startsWith('https://github.com/') && h('a', { href: update.page, target: '_blank', rel: 'noopener' }, tr('Сторінка на GitHub')),
      h('button', { onclick: () => d.close() }, tr('Скасувати')))));
}

/** Панель перезапускається. Щойно вона відповість, відкриває нову сторінку. */
function waitForUpdate(d) {
  d.oncancel = e => e.preventDefault();
  d.replaceChildren(h('p', {}, tr('Панель оновлюється. Сторінка відкриється знову сама.')));
  shell = null;
  let gone = false;
  const started = Date.now();
  const timer = setInterval(async () => {
    try { await fetch('/api/session'); if (gone) location.reload(); }
    catch { gone = true; }
    if (Date.now() - started > 120000) { clearInterval(timer); d.replaceChildren(h('p', { class: 'notice bad' }, tr('Панель не запустилася. Запустіть RustServerManagerPRO.exe вручну.'))); }
  }, 300);
}

function confirmClose() {
  const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr('Закрити панель?')),
    h('p', {}, tr('Сервери Rust працюватимуть далі. Щоб знову відкрити панель, запустіть RustServerManagerPRO.exe.')),
    h('div', { class: 'row' },
      act(tr('Закрити панель'), 'danger', async () => { await api('POST', '/shutdown'); d.close(); shell = null; root.replaceChildren(h('div', { class: 'gate' }, h('div', { class: 'card stack' }, brand(), h('p', {}, tr('Панель закрито. Цю сторінку можна закрити.'))))); }),
      h('button', { onclick: () => d.close() }, tr('Скасувати')))));
}

function renderMain() {
  const { id, tab } = route();
  const s = current();
  if (!isAdmin() && ['new', 'access'].includes(id)) return location.replace('#/');
  if (id === 'new') return draw('new', drawNew);
  if (id === 'access') return draw('access', () => { const body = h('div', { class: 'stack page' }); shell.main.replaceChildren(body); drawAccess(body); });
  if (!s) {
    if (id) return location.replace('#/');
    draw('overview', drawOverview);
    return updateOverview();
  }
  // Вкладка модів залежить від стану сервера, решта зберігає введене під час оновлень.
  const key = `${id}/${tab}` + (tab === 'mods' ? `/${s.state}/${s.oxideVersion}` : ['plugins', 'permissions'].includes(tab) ? `/${s.oxideVersion}` : '');
  draw(key, () => {
    shell.head = h('div');
    shell.aside = shell.tick = null;
    const body = h('div', { class: tab === 'console' ? 'live' : tab === 'plugins' && s.oxideVersion ? '' : 'stack page' });
    shell.main.replaceChildren(shell.head,
      h('nav', { class: 'tabs', 'aria-label': tr('Розділи сервера') }, tabsOf(s).map(([k, label]) =>
        h('a', { href: `#/${id}/${k}`, 'aria-current': k === tab ? 'page' : null }, icon(k), label))), body);
    ({ console: drawConsole, settings: drawSettings, cfg: drawCfg, mods: drawMods, plugins: drawPlugins,
      players: drawPlayers, map: drawMap, permissions: drawPermissions, backups: drawBackups, automation: drawAutomation })[tab](s, body);
  });
  renderHead(s);
  if (shell.aside) renderAside(s);
  shell.tick?.();
}

function draw(key, fn) {
  if (view === key) return;
  cleanup?.(); cleanup = null;
  view = key;
  fn();
  shell.main.scrollTop = 0;
}

function serverButtons(s) {
  const post = action => () => api('POST', `/servers/${s.id}/${action}`), admin = isAdmin();
  return {
    notInstalled: () => [admin && act(tr('Встановити'), 'primary', post('install'), null, 'update')],
    installing: () => [admin && act(tr('Скасувати'), '', post('cancel'))],
    stopped: () => s.restartPending ? [act(tr('Скасувати перезапуск'), '', post('stop'))]
      : [admin && act(tr('Оновити Rust'), '', post('install'), null, 'update'), act(tr('Запустити'), 'primary', post('start'), null, 'play')],
    starting: () => [act(tr('Зупинити'), '', post('stop'), null, 'stop')],
    running: () => [act(tr('Перезапустити'), '', post('restart'), null, 'restart'), act(tr('Зупинити'), '', post('stop'), null, 'stop')],
    stopping: () => [],
  }[s.state]().filter(Boolean);
}

function renderHead(s) {
  const memory = isLive(s) ? Math.round(100 * s.memoryMb / s.settings.memoryMb) : 0;
  patch(shell.head, [s.state, s.activity, s.restartPending, s.needsRestart, s.settings.name, memory > 85 && memory], () => h('div', { class: 'stack' },
    h('div', { class: 'row spread' }, h('div', { class: 'row' }, h('h2', {}, s.settings.name), badge(s)), h('div', { class: 'row' }, serverButtons(s))),
    memory > 85 && h('p', { class: 'notice bad' }, tr`Зайнято ${memory}% виділеної памʼяті. Якщо вона скінчиться, сервер аварійно завершиться. Збільште ліміт і перезапустіть сервер.`),
    s.needsRestart && h('p', { class: 'notice' }, tr('Налаштування змінено. Вони почнуть діяти після перезапуску сервера.'))));
}

/** Живі показники поруч із консоллю. */
function renderAside(s) {
  const memory = 100 * s.memoryMb / s.settings.memoryMb;
  const meter = (label, value, percent) => h('div', {}, h('div', { class: 'row spread' }, h('span', { class: 'dim' }, label), h('b', {}, value)), led(percent));
  patch(shell.aside, [s.state, s.memoryMb, Math.round(s.cpuPercent), s.players, Math.round(s.fps), s.settings], () => [
    gauge(memory, tr`${gb(s.memoryMb)} із ${gb(s.settings.memoryMb)} ГБ`),
    meter(tr`Процесор, ядер ${s.settings.cores.length}`, `${Math.round(s.cpuPercent)}%`, s.cpuPercent),
    h('div', {}, h('div', { class: 'row spread' }, h('span', { class: 'dim' }, tr('Гравців')), h('b', {}, tr`${s.players} з ${s.settings.maxPlayers}`))),
    h('div', { class: 'row spread' }, h('span', { class: 'dim' }, tr('Кадрів за секунду')), h('b', {}, s.state === 'running' ? String(Math.round(s.fps)) : tr('немає'))),
    h('div', { class: 'row spread' }, h('span', { class: 'dim' }, tr('Порт гри')), h('b', {}, String(s.settings.gamePort))),
  ]);
}

// ---- Огляд ----

function drawOverview() {
  const chart = areaChart({ max: 100, unit: '%', capacity: data.historyCapacity, seconds: data.historySeconds, label: tr('Навантаження процесора') });
  const o = shell.overview = { chart, kpis: h('div', { class: 'kpis' }), ram: h('div'), cores: h('section', { class: 'card' }), memory: h('section', { class: 'card' }), cards: h('div', { class: 'cards' }), servers: {} };
  shell.main.replaceChildren(h('div', { class: 'stack' },
    h('div', { class: 'row spread' }, h('div', {}, h('h2', {}, tr('Огляд')), h('p', { class: 'dim small' }, tr('Навантаження ПК і всі сервери Rust.'))),
      isAdmin() && h('button', { class: 'primary', onclick: () => go('new', '') }, icon('add'), tr('Створити сервер'))),
    h('section', { class: 'card hero' }, h('div', {}, o.kpis, chart.el), o.ram),
    h('div', { class: 'duo' }, o.cores, o.memory), o.cards));
}

function updateOverview() {
  const { machine: m, servers } = data, o = shell.overview;
  const players = servers.reduce((n, s) => n + s.players, 0), running = servers.filter(s => s.state === 'running').length;
  const kpi = (label, value) => h('div', { class: 'kpi' }, h('span', { class: 'dim small' }, label), h('b', {}, value));
  patch(o.kpis, [Math.round(m.cpuPercent), players, running, servers.length], () => [
    kpi(tr('Процесор'), `${Math.round(m.cpuPercent)}%`), kpi(tr('Працює серверів'), tr`${running} з ${servers.length}`), kpi(tr('Гравців онлайн'), String(players))]);
  o.chart.update(m.cpuHistory);
  patch(o.ram, [gb(m.usedRamMb)], () => [gauge(100 * m.usedRamMb / m.totalRamMb, tr('памʼяті зайнято')), h('span', { class: 'dim' }, tr`${gb(m.usedRamMb)} із ${gb(m.totalRamMb)} ГБ`)]);

  const spread = servers.map(s => [s.id, s.settings.name, s.color, s.settings.cores, s.settings.memoryMb]);
  const cpus = Array.from({ length: m.cpuCount }, (_, i) => i);
  patch(o.cores, spread, () => {
    const shared = cpus.filter(i => servers.filter(s => s.settings.cores.includes(i)).length > 1);
    const free = cpus.filter(i => !servers.some(s => s.settings.cores.includes(i))).length;
    const heat = h('div', { class: 'heat' },
      servers.map(s => h('div', { class: `line-row tone${s.color}` }, h('span', { title: s.settings.name }, s.settings.name), cpus.map(i => {
        const on = s.settings.cores.includes(i);
        return h('span', { class: 'cell' + (on ? ' on' : '') + (on && shared.includes(i) ? ' shared' : ''), title: tr`Ядро ${i}: ${on ? s.settings.name : tr('не використовує')}` });
      }))),
      h('div', { class: 'line-row' }, h('span', { class: 'dim' }, servers.length ? tr('Ядро') : tr('Усі вільні')), cpus.map(i => h('span', { class: 'num' }, String(i)))));
    heat.style.setProperty('--n', m.cpuCount);
    return [h('div', { class: 'row spread' }, h('h3', {}, tr('Ядра процесора')), h('span', { class: 'dim small' }, tr`Вільних: ${free} з ${m.cpuCount}`)), heat,
      shared.length ? h('p', { class: 'small dim' }, tr`Жовта рамка: ядро ділять кілька серверів (${shared.join(', ')}).`) : null];
  });

  const reserved = servers.reduce((n, s) => n + s.settings.memoryMb, 0);
  patch(o.memory, spread, () => [h('h3', {}, tr('Виділена памʼять')), h('div', { class: 'donut' },
    h('div', { class: 'ring' }, donut(servers.map(s => ({ value: s.settings.memoryMb, color: s.color })), Math.max(reserved, m.totalRamMb)),
      h('div', {}, h('b', {}, gb(reserved)), h('span', { class: 'small dim' }, tr`із ${gb(m.totalRamMb)} ГБ`))),
    h('div', { class: 'legend' }, servers.map(s => h('div', {}, h('span', { class: `chip tone${s.color}` }), h('span', { class: 'name' }, s.settings.name), h('b', {}, tr`${gb(s.settings.memoryMb)} ГБ`))),
      h('div', { class: 'dim' }, h('span', { class: 'name' }, tr('Не розподілено')), tr`${gb(Math.max(0, m.totalRamMb - reserved))} ГБ`)))]);

  patch(o.cards, servers.map(s => s.id), () => {
    o.servers = {};
    if (!servers.length) return card(h('h3', {}, tr('Серверів ще немає')), h('p', { class: 'dim' }, !isAdmin() ? tr('Їх створює адміністратор.') : tr('Створіть перший сервер: задайте назву, карту, ядра й памʼять. Панель сама завантажить Rust.')));
    return servers.map(s => (o.servers[s.id] = h('section', { class: `card stack tone${s.color}` }, h('div'), h('div', { class: 'stack' }), h('div', { class: 'row' }))));
  });
  for (const s of servers) {
    const [head, live, buttons] = o.servers[s.id].children;
    const memory = 100 * s.memoryMb / s.settings.memoryMb;
    patch(head, [s.settings.name, s.state, s.activity, s.restartPending, s.oxideVersion], () => h('div', { class: 'row' }, h('span', { class: 'tile' }, icon('server')),
      h('div', {}, h('h3', {}, s.settings.name), h('div', { class: 'row' }, badge(s), s.oxideVersion && h('span', { class: 'small dim' }, 'uMod')))));
    patch(live, [s.memoryMb, s.players, Math.round(s.cpuPercent), Math.round(s.fps), s.settings, s.cpuHistory], () => [
      h('div', {}, h('div', { class: 'row spread small' }, h('span', { class: 'dim' }, tr('Памʼять')), h('span', {}, tr`${gb(s.memoryMb)} із ${gb(s.settings.memoryMb)} ГБ`)), led(memory, 20)),
      h('div', { class: 'figures' }, [[tr('Гравців'), `${s.players}/${s.settings.maxPlayers}`], [tr('Процесор'), `${Math.round(s.cpuPercent)}%`], ['FPS', isLive(s) ? String(Math.round(s.fps)) : tr('немає')]].map(([k, v]) => h('div', {}, h('span', { class: 'small dim' }, k), h('b', {}, v)))),
      spark(s.cpuHistory, 100, data.historyCapacity)]);
    patch(buttons, [s.state, s.restartPending], () => [h('button', { onclick: () => go(s.id) }, icon('console'), tr('Відкрити')), h('span', { class: 'push' }), serverButtons(s).at(-1)]);
  }
}

// ---- Консоль ----

function drawConsole(s, body) {
  const out = h('div', { class: 'console', role: 'log', tabIndex: 0, 'aria-label': tr('Вивід консолі') });
  const input = h('input', { placeholder: tr('Команда, наприклад status'), 'aria-label': tr('Команда'), autocomplete: 'off', spellcheck: false });
  const history = JSON.parse(sessionStorage.getItem('history') ?? '[]');
  let at = history.length;
  input.addEventListener('keydown', e => {
    if (e.key !== 'ArrowUp' && e.key !== 'ArrowDown') return;
    e.preventDefault();
    at = Math.max(0, Math.min(history.length, at + (e.key === 'ArrowUp' ? -1 : 1)));
    input.value = history[at] ?? '';
  });
  const send = h('button', { class: 'primary' }, tr('Надіслати'));
  shell.aside = h('aside', { class: 'card' });
  body.append(h('div', { class: 'card terminal' }, out, isAdmin() && h('form', {
    class: 'prompt',
    async onsubmit(e) {
      e.preventDefault();
      const command = input.value.trim();
      if (!command) return;
      try {
        api('POST', `/servers/${s.id}/command`, { command }).catch(err => { toast(err.message, true); if (!input.value) input.value = command; });
        if (history.at(-1) !== command) history.push(command);
        at = history.length;
        sessionStorage.setItem('history', JSON.stringify(history.slice(-100)));
        input.value = '';
      } finally { input.focus(); }
    },
  }, input, send)), shell.aside);

  const source = new EventSource(`/api/servers/${s.id}/console`);
  let queue = [];
  source.onmessage = e => {
    queue.push(JSON.parse(e.data));
    if (queue.length === 1) setTimeout(flush, 30);
  };
  function flush() {
    const stick = out.scrollHeight - out.scrollTop - out.clientHeight < 40;
    out.append(...queue.map(l => h('div', { class: l.kind }, h('time', {}, new Date(l.time).toLocaleTimeString(lang)), l.kind === 'panel' || l.kind === 'error' ? trServer(l.text) : l.text)));
    queue = [];
    while (out.childElementCount > 2000) out.firstChild.remove();
    if (stick) out.scrollTop = out.scrollHeight;
  }
  cleanup = () => source.close();
}

// ---- Налаштування ----

function settingsForm(values, id, submitLabel, onSubmit) {
  const m = data.machine;
  const f = (name, label, props = {}, hint) => h('label', { class: 'field' + (props.wide ? ' wide' : '') }, h('span', {}, label),
    h('input', { name, value: values[name], type: 'number', required: props.type !== 'text' || name === 'name', ...props, wide: null }), hint && h('span', { class: 'small dim' }, hint));
  const warnings = h('div', { class: 'stack', 'aria-live': 'polite' });
  const others = data.servers.filter(s => s.id !== id);
  const read = () => {
    const d = new FormData(form);
    const n = k => Number(d.get(k));
    return {
      ...values, // поля, які змінюють на інших вкладках
      name: d.get('name').trim(), description: d.get('description').trim(), level: d.get('level'),
      gamePort: n('gamePort'), queryPort: n('queryPort'), rconPort: n('rconPort'), appPort: n('appPort'),
      seed: n('seed'), worldSize: n('worldSize'), maxPlayers: n('maxPlayers'), saveInterval: n('saveInterval'),
      cores: d.getAll('cores').map(Number), memoryMb: Math.round(n('memoryGb') * 1024), autoRestart: d.has('autoRestart'),
    };
  };
  let timer;
  const check = () => {
    clearTimeout(timer);
    timer = setTimeout(async () => {
      try {
        const list = await api('POST', '/warnings' + (id ? `?id=${id}` : ''), read());
        warnings.replaceChildren(...list.map(t => h('p', { class: 'notice' }, trServer(t))));
      } catch { /* неповні поля перевірить збереження */ }
    }, 250);
  };
  const submit = h('button', { class: 'primary' }, submitLabel);
  const form = h('form', {
    class: 'settings', oninput: check,
    onsubmit(e) { e.preventDefault(); run(submit, () => onSubmit(read())); },
  },
  h('section', { class: 'card' }, h('h3', {}, tr('Сервер')), h('div', { class: 'fields' },
    f('name', tr('Назва'), { type: 'text', maxLength: 100, wide: true }, tr('Так сервер бачитимуть гравці у списку')),
    f('description', tr('Опис'), { type: 'text', maxLength: 300, wide: true }, tr('Для нового рядка напишіть \\n')),
    f('maxPlayers', tr('Гравців, максимум'), { min: 1, max: 500 }),
    f('saveInterval', tr('Збереження, секунд'), { min: 60, max: 3600 }, tr('Як часто записувати світ')))),
  h('section', { class: 'card' }, h('h3', {}, tr('Карта')), h('div', { class: 'fields' },
    h('label', { class: 'field' }, h('span', {}, tr('Тип')), h('select', { name: 'level' }, Object.entries(LEVELS).map(([v, t]) => h('option', { value: v, selected: v === values.level }, t)))),
    f('worldSize', tr('Розмір'), { min: 1000, max: 6000 }, tr('Від 1000 до 6000. Більша карта потребує більше памʼяті')),
    f('seed', 'Seed', { min: 0, max: 2147483647 })),
    id && h('p', { class: 'small dim' }, tr('Якщо змінити тип, розмір або seed, сервер почне новий світ.'))),
  h('section', { class: 'card' }, h('h3', {}, tr('Ресурси')),
    h('fieldset', {}, h('legend', {}, tr('Ядра процесора')), h('div', { class: 'pick' }, Array.from({ length: m.cpuCount }, (_, i) => {
      const owner = others.find(s => s.settings.cores.includes(i));
      return h('label', { title: owner ? tr`Ядро ${i}, його використовує «${owner.settings.name}»` : tr`Ядро ${i}` },
        h('input', { type: 'checkbox', name: 'cores', value: String(i), checked: values.cores.includes(i), 'aria-label': tr`Ядро ${i}` }), String(i),
        owner && h('i', { class: `tone${owner.color}` }));
    })), others.length ? h('p', { class: 'small dim' }, tr('Кольорова смужка: ядро вже віддано іншому серверу.')) : null),
    h('div', { class: 'fields' }, h('label', { class: 'field' }, h('span', {}, tr('Памʼять, ГБ')),
      h('input', { name: 'memoryGb', type: 'number', min: 2, max: Math.floor(m.totalRamMb / 1024 * 2) / 2, step: .5, value: values.memoryMb / 1024, required: true }),
      h('span', { class: 'small dim' }, tr('Жорсткий ліміт для цього сервера')))),
    warnings),
  h('section', { class: 'card' }, h('h3', {}, tr('Мережа')), h('div', { class: 'fields' },
    f('gamePort', tr('Порт гри'), { min: 1024, max: 65535 }, tr('UDP, відкрийте на роутері')), f('queryPort', tr('Порт запитів'), { min: 1024, max: 65535 }, tr('UDP, відкрийте на роутері')),
    f('appPort', tr('Порт Rust+'), { min: 1024, max: 65535 }, tr('TCP, для мобільного застосунку')), f('rconPort', tr('Порт RCON'), { min: 1024, max: 65535 }, tr('Лише для панелі, не відкривайте')))),
  h('label', { class: 'check' }, h('input', { type: 'checkbox', class: 'switch', role: 'switch', name: 'autoRestart', checked: values.autoRestart }), tr('Перезапускати сервер після збою')),
  h('div', {}, submit));
  check();
  return form;
}

async function drawNew() {
  shell.main.replaceChildren(h('p', { class: 'dim' }, tr('Підбираю вільні ядра й порти…')));
  let defaults;
  try { defaults = await api('GET', '/defaults'); } catch (e) { return toast(e.message, true); }
  if (view !== 'new') return;
  shell.main.replaceChildren(h('div', { class: 'stack page' }, h('h2', {}, tr('Новий сервер')),
    h('p', { class: 'dim' }, tr('Після створення панель завантажить Rust. Це кілька гігабайтів, хід видно в консолі.')),
    settingsForm(defaults, null, tr('Створити сервер'), async v => { const s = await api('POST', '/servers', v); await refresh(); go(s.id); })));
  shell.main.querySelector('input').focus();
}

function drawSettings(s, body) {
  const url = `/servers/${s.id}`;
  body.append(
    settingsForm(s.settings, s.id, tr('Зберегти налаштування'), async v => { await api('PUT', url, v); toast(tr('Налаштування збережено')); }),
    card(h('h3', {}, tr('Файли')), h('p', { class: 'dim' }, s.dir),
    h('div', {}, h('button', { class: 'danger', onclick: () => confirmDelete(s) }, tr('Видалити сервер')))));
}

function confirmDelete(s) {
  const name = h('input', { autocomplete: 'off' });
  const ok = h('button', { class: 'danger', disabled: true }, tr('Видалити сервер'));
  name.oninput = () => { ok.disabled = name.value !== s.settings.name; };
  const d = openDialog(h('form', {
    class: 'stack',
    async onsubmit(e) {
      e.preventDefault();
      if (await run(ok, () => api('POST', `/servers/${s.id}/delete`, { name: name.value }), tr('Сервер видалено'))) d.close();
    },
  }, h('h3', {}, tr`Видалити «${s.settings.name}»?`),
  h('p', {}, tr('Буде видалено файли сервера, світ, плагіни та їхні дані. Скасувати це неможливо. Резервні копії лишаться на диску в теці backups.')),
  h('label', { class: 'field' }, h('span', {}, tr('Введіть назву сервера')), name),
  h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
}

// ---- server.cfg ----

const LEVELS_CFG = [
  ['standard', tr('Стандарт'), tr('Найпотрібніше для більшості серверів.')],
  ['advanced', tr('Розширений'), tr('Стандарт і ще понад 80 параметрів: поранення, руйнування за матеріалами, NPC, поява ресурсів, ферма.')],
  ['pro', tr('Профі'), tr('Усі параметри гри. Шукайте за назвою або словом з опису.')],
];
const drafts = new Map(); // незбережені зміни переживають перехід між вкладками

async function drawCfg(s, body) {
  const url = `/servers/${s.id}/cfg`;
  let file;
  try { file = await api('GET', url); } catch (e) { return toast(e.message, true); }
  if (!body.isConnected) return;
  let saved = file.text;
  const auto = cfg.parse(file.auto);
  const draft = drafts.get(s.id);
  let text = draft?.base === saved ? draft.text : saved;
  let lines = cfg.parse(text);
  let raw = false;
  let level = LEVELS_CFG.some(([k]) => k === localStorage.getItem('cfgLevel')) ? localStorage.getItem('cfgLevel') : 'standard';
  let game = null; // усі параметри гри, потрібні лише рівню «Профі»

  const content = h('div', { class: 'stack' });
  const status = h('span', { class: 'dim', 'aria-live': 'polite' });
  const filter = h('input', { type: 'search', placeholder: tr('Знайти параметр'), 'aria-label': tr('Знайти параметр'), oninput: () => applyFilter(), onkeydown: e => { if (e.key === 'Enter') e.preventDefault(); } });
  const levels = h('div', { class: 'tabs levels', role: 'group', 'aria-label': tr('Рівень налаштувань') }, LEVELS_CFG.map(([key, title]) => h('button', { type: 'button', 'data-level': key, onclick: () => { level = key; localStorage.setItem('cfgLevel', key); render(); } }, title)));
  const about = h('p', { class: 'small dim' });
  const mode = h('button', { type: 'button', onclick: () => { raw = !raw; lines = cfg.parse(text); render(); } });
  const save = h('button', { type: 'submit', class: 'primary' }, tr('Зберегти'));
  const apply = h('button', { type: 'button', onclick: () => submit(true) }, tr('Зберегти й застосувати'));
  const undo = h('button', { type: 'button', class: 'link', onclick: () => { text = saved; lines = cfg.parse(text); changed(); render(); } }, tr('Скасувати зміни'));

  function changed() {
    const dirty = text !== saved;
    if (dirty) drafts.set(s.id, { base: saved, text }); else drafts.delete(s.id);
    status.textContent = dirty ? tr('Є незбережені зміни') : tr('Усі зміни збережено');
    save.disabled = undo.hidden = !dirty;
    apply.hidden = current()?.state !== 'running';
  }
  const update = next => { lines = next; text = cfg.stringify(lines); changed(); };

  /** Текст для пошуку. На рівні «Профі» наші параметри знаходяться і за описом із гри, обома мовами. */
  function found(item, more = '') {
    const own = level === 'pro' && game?.find(i => i.key === item.key);
    return cfg.forSearch(`${item.label} ${item.hint ?? ''} ${item.key} ${more} ${own ? `${own.hint} ${own.original ?? ''}` : ''}`);
  }
  function row(item) {
    if (item.type === 'tags') return tagsRow(item);
    const own = () => cfg.get(lines, item.key);
    const inherited = cfg.get(auto, item.key) ?? item.def;
    const value = own() ?? inherited;
    const props = { 'aria-label': item.label };
    const put = v => { update(cfg.set(lines, item.key, v)); mark(); };
    let control;
    if (item.type === 'bool') control = h('input', { ...props, type: 'checkbox', class: 'switch', role: 'switch', checked: cfg.isOn(value), onchange: () => put(String(control.checked)) });
    else if (item.type === 'pick') {
      const options = item.options.some(([v]) => v === value) ? item.options : [...item.options, [value, value]];
      control = h('select', { ...props, onchange: () => put(control.value) }, options.map(([v, t]) => h('option', { value: v, selected: v === value }, t)));
    } else if (item.type === 'text') control = h('input', { ...props, type: item.url ? 'url' : 'text', pattern: '[^"]*', title: tr('Без лапок "'), maxLength: 500, value, oninput: () => put(control.value.trim()) });
    else control = h('input', { ...props, type: 'number', min: item.min, max: item.max, step: item.type === 'int' ? 1 : 'any', required: true, value, oninput: () => { if (control.value !== '') put(control.value); } });
    const shown = item.type === 'bool' ? (cfg.isOn(item.def) ? tr('увімкнено') : tr('вимкнено')) : item.type === 'pick' ? item.options.find(([v]) => v === item.def)[1] : item.def || tr('порожньо');
    const reset = h('button', { type: 'button', class: 'link small', title: tr`Повернути типове значення: ${shown}`, onclick() {
      if (item.type === 'bool') control.checked = cfg.isOn(item.def); else control.value = item.def;
      put(item.def);
      control.focus();
    } }, tr('Типове'));
    const same = v => item.type === 'bool' ? cfg.isOn(v) === cfg.isOn(item.def) : item.type === 'int' || item.type === 'num' ? Number(v) === Number(item.def) : v === item.def;
    function mark() { reset.hidden = same(own() ?? inherited); }
    mark();
    return h('div', { class: 'param', 'data-find': found(item) },
      h('div', {}, item.label === item.key ? h('code', {}, item.key) : h('b', {}, item.label), item.hint && h('div', { class: 'small dim', title: item.original }, item.hint), item.label !== item.key && h('code', { class: 'small dim' }, item.key)),
      h('div', { class: 'row' }, reset, control));
  }

  function tagsRow(item) {
    const value = () => cfg.get(lines, item.key) ?? cfg.get(auto, item.key) ?? item.def;
    const count = h('span', { class: 'small dim', 'aria-live': 'polite' });
    const clear = h('button', { type: 'button', class: 'link small', onclick: () => put('') }, tr('Зняти всі'));
    const known = cfg.TAGS.flatMap(g => g.tags.map(([v]) => v));
    // Теги, яких немає в переліку, теж показуємо, щоб не загубити їх.
    const extra = cfg.splitTags(value()).filter(t => !known.includes(t));
    const groups = [...cfg.TAGS, ...(extra.length ? [{ title: tr('Інші'), tags: extra.map(t => [t, t]) }] : [])];
    const boxes = [];
    const box = ([tag, label]) => {
      const input = h('input', { type: 'checkbox', value: tag, onchange: () => put(cfg.toggleTag(value(), tag, input.checked)) });
      boxes.push(input);
      return h('label', { title: tag }, input, label);
    };
    function put(v) { update(cfg.set(lines, item.key, v)); mark(); }
    function mark() {
      const on = cfg.splitTags(value());
      for (const b of boxes) b.checked = on.includes(b.value);
      count.textContent = on.length ? tr`Вибрано: ${on.length}` : tr('Нічого не вибрано');
      clear.hidden = !on.length;
    }
    const names = groups.flatMap(g => [g.title, ...g.tags.flat()]).join(' ');
    const el = h('div', { class: 'param wide', 'data-find': found(item, names) },
      h('div', {}, h('b', {}, item.label), h('div', { class: 'small dim' }, item.hint), h('code', { class: 'small dim' }, item.key)),
      h('div', { class: 'row' }, clear, count),
      h('div', { class: 'tags' }, groups.map(g => h('fieldset', {}, h('legend', {}, g.title, g.one && h('span', { class: 'small dim' }, tr(' один із групи'))), h('div', { class: 'row' }, g.tags.map(box))))));
    mark();
    return el;
  }

  const groups = () => level === 'standard' ? cfg.GROUPS : [...cfg.GROUPS, ...cfg.ADVANCED];
  const shown = () => new Set([...groups().flatMap(g => g.items.map(i => i.key)), ...(level === 'pro' && game ? game.map(i => i.key) : [])]);

  /** Рівень «Профі»: решта параметрів гри, згорнута за першим словом назви. */
  function allRows() {
    const known = new Set(groups().flatMap(g => g.items.map(i => i.key)));
    const rest = game.filter(i => !known.has(i.key));
    const byName = Map.groupBy(rest, i => i.key.split('.')[0]);
    return h('section', { class: 'card', id: 'cfg-all' }, h('h3', {}, tr`Усі параметри гри (${rest.length})`),
      h('p', { class: 'small dim' }, tr('Пояснення написали розробники гри. Змінюйте лише те, що розумієте: деякі значення можуть зламати сервер.')),
      h('div', { class: 'found' }),
      h('div', { class: 'config by-name' }, [...byName].map(([name, items]) => {
        const own = items.filter(i => cfg.get(lines, i.key) !== undefined).length;
        const inside = h('div', { class: 'inside' });
        const el = h('details', { ontoggle: () => { if (el.open && !inside.childNodes.length) inside.append(...items.map(row)); } },
          h('summary', {}, h('b', {}, name), ' ', h('span', { class: 'small dim' }, items.length, own > 0 && tr`, у файлі: ${own}`)), inside);
        return el;
      })));
  }

  function otherRow(l) {
    const replace = v => { const next = cfg.set([], l.name, v)[0]; update(lines.map(x => x === l ? next : x)); l = next; };
    const label = { 'aria-label': l.name };
    const control = !l.single ? h('code', { class: 'small' }, l.text.trim().slice(l.name.length).trim())
      : cfg.isBool(l.value) ? h('input', { ...label, type: 'checkbox', class: 'switch', role: 'switch', checked: cfg.isOn(l.value), onchange: () => replace(String(control.checked)) })
        : h('input', { ...label, type: 'text', pattern: '[^"]*', title: tr('Без лапок "'), value: l.value, oninput: () => replace(control.value.trim()) });
    return h('div', { class: 'param', 'data-find': l.name },
      h('div', {}, h('code', {}, l.name), cfg.MANAGED.has(l.name) && h('div', { class: 'small warn' }, tr('Цей параметр уже є у вкладці «Налаштування». Краще видаліть його звідси.'))),
      h('div', { class: 'row' }, h('button', { type: 'button', class: 'link small danger', 'aria-label': tr`Видалити ${l.name}`, onclick: () => { update(lines.filter(x => x !== l)); render(); } }, tr('Видалити')), control));
  }

  function others() {
    const name = h('input', { type: 'text', placeholder: tr('server.назва'), 'aria-label': tr('Назва параметра'), autocomplete: 'off', spellcheck: false });
    const value = h('input', { type: 'text', placeholder: tr('true, false, число або текст'), 'aria-label': tr('Значення'), autocomplete: 'off' });
    const add = () => {
      const key = name.value.trim().toLowerCase();
      if (!cfg.NAME.test(key)) { toast(tr('Назва має бути англійською і з крапкою, наприклад server.pve.'), true); return name.focus(); }
      if (cfg.MANAGED.has(key)) return toast(tr('Цей параметр змінюється у вкладці «Налаштування».'), true);
      if (value.value.includes('"')) { toast(tr('Значення не може містити лапки ".'), true); return value.focus(); }
      update(cfg.set(lines, key, value.value.trim()));
      render();
      toast(tr`${key}: додано`);
    };
    const enter = e => { if (e.key === 'Enter') { e.preventDefault(); add(); } };
    name.onkeydown = value.onkeydown = enter;
    const known = shown();
    const rest = lines.filter(l => l.name && !known.has(l.name));
    return h('section', { class: 'card' }, h('h3', {}, tr('Інші параметри')),
      h('p', { class: 'small dim' }, tr('Параметри, яких немає в групах вище. Для true і false зʼявиться перемикач.')),
      rest.map(otherRow), h('div', { class: 'add-param' }, name, value, h('button', { type: 'button', onclick: add }, tr('Додати'))));
  }

  function applyFilter() {
    const q = cfg.forSearch(filter.value.trim());
    let any = false;
    for (const section of content.querySelectorAll('section:not(#cfg-all)')) {
      let hit = false;
      for (const p of section.querySelectorAll('.param')) { p.hidden = !p.dataset.find.includes(q); hit ||= !p.hidden; }
      section.hidden = q !== '' && !hit;
      any ||= !section.hidden;
    }
    const all = content.querySelector('#cfg-all');
    if (all) {
      const known = new Set(groups().flatMap(g => g.items.map(i => i.key)));
      const hits = q ? game.filter(i => !known.has(i.key) && cfg.matches(i, q)) : [];
      all.querySelector('.by-name').hidden = q !== '';
      // Знайдене можна змінити, тому згорнуті групи потім будуються заново.
      if (q) for (const el of all.querySelectorAll('details')) { el.open = false; el.lastChild.replaceChildren(); }
      all.querySelector('.found').replaceChildren(...hits.slice(0, 100).map(row), hits.length > 100 ? h('p', { class: 'dim' }, tr`Показано ${100} з ${hits.length}. Уточніть пошук.`) : '');
      all.hidden = q !== '' && !hits.length;
      any ||= !all.hidden;
    }
    const none = content.querySelector('.none');
    if (none) none.hidden = any;
  }

  function render() {
    mode.textContent = raw ? tr('Показати поля') : tr('Показати текст');
    filter.hidden = levels.hidden = about.hidden = raw;
    for (const b of levels.children) b.setAttribute('aria-pressed', String(b.dataset.level === level));
    about.textContent = LEVELS_CFG.find(([k]) => k === level)[2];
    if (level === 'pro' && !game && !raw) {
      cfg.loadGame(lang).then(list => { game = list; if (level === 'pro' && !raw) render(); }).catch(() => toast(tr('Не вдалося завантажити перелік параметрів.'), true));
    }
    if (raw) {
      const area = h('textarea', { rows: 22, spellcheck: false, 'aria-label': 'server.cfg', value: text, oninput: () => { text = area.value; changed(); } });
      content.replaceChildren(h('section', { class: 'card stack' }, area, h('p', { class: 'small dim' }, tr('По одному параметру на рядок, наприклад '), h('code', {}, 'decay.scale 0.5'), tr('. Коментар починається з //.'))));
    } else {
      content.replaceChildren(h('div', { class: 'cfg-groups' }, groups().map(g => h('section', { class: 'card' }, h('h3', {}, g.title), g.note && h('p', { class: 'small dim' }, g.note), g.items.map(row)))),
        level === 'pro' && game ? allRows() : '', others(), h('p', { class: 'dim none', hidden: true }, level === 'pro' ? tr('Нічого не знайдено. Додайте параметр вручну в «Інших параметрах».') : tr('Нічого не знайдено. Пошукайте на рівні «Профі»: там є всі параметри гри.')));
      applyFilter();
    }
  }

  async function submit(live) {
    if (!form.checkValidity()) { filter.value = ''; applyFilter(); isValid(form); return; }
    const sent = text;
    await run(live ? apply : save, async () => {
      await api('PUT', url, { text: sent });
      saved = sent;
      if (live) await api('POST', `/servers/${s.id}/command`, { command: 'server.readcfg' });
    }, live ? tr('Збережено й застосовано') : tr('server.cfg збережено'));
    changed();
  }

  const form = h('form', { class: 'stack', noValidate: true, onsubmit: e => { e.preventDefault(); submit(false); } }, h('div', { class: 'cfg-levels' }, levels, about), h('div', { class: 'cfg-top' }, filter, mode),
  h('p', { class: 'small dim' }, tr('Зміни діють після перезапуску. «Зберегти й застосувати» на працюючому сервері вмикає їх одразу, але деякі параметри все одно потребують перезапуску.')), content,
  h('div', { class: 'save-bar' }, status, h('div', { class: 'row' }, undo, apply, save)));
  body.append(form);
  render();
  changed();
  shell.tick = () => { apply.hidden = current()?.state !== 'running'; };
}

window.addEventListener('beforeunload', e => { if (drafts.size) e.preventDefault(); });

// ---- Моди ----

async function drawMods(s, body) {
  const url = `/servers/${s.id}`;
  const locked = s.state !== 'stopped';
  const latest = h('span', { class: 'dim' });
  const install = act(s.oxideVersion ? tr('Оновити uMod') : tr('Встановити uMod'), s.oxideVersion ? '' : 'primary', () => api('POST', `${url}/oxide`));
  const remove = act(tr('Видалити uMod'), 'danger', () => api('POST', `${url}/oxide/remove`));
  install.disabled = remove.disabled = locked;
  body.append(card(h('h3', {}, 'uMod (Oxide)'),
    h('p', {}, tr('Дає змогу ставити плагіни. Після оновлення Rust панель встановлює uMod знову сама.')),
    h('p', { class: 'row' }, h('span', {}, s.oxideVersion ? tr`Встановлено версію ${s.oxideVersion}.` : tr('Не встановлено.')), latest),
    locked ? h('p', { class: 'notice' }, s.state === 'notInstalled' ? tr('Спершу встановіть сервер.') : s.state === 'installing' ? tr('Триває встановлення.') : tr('Щоб змінити uMod, зупиніть сервер.')) : '',
    h('div', { class: 'row' }, install, s.oxideVersion && remove),
    s.oxideVersion ? h('p', { class: 'small dim' }, tr('Під час видалення панель звіряє файли Rust зі Steam. Плагіни та їхні дані залишаються.')) : ''));
  try {
    const { version } = await api('GET', '/oxide/latest');
    latest.textContent = s.oxideVersion === version ? tr('Це остання версія.') : tr`Остання версія ${version}.`;
  } catch { latest.textContent = tr('Не вдалося дізнатися останню версію.'); }
}

// ---- Плагіни ----

/** Перевіряє поля. Поле з помилкою може бути у згорнутому розділі, тож спершу розгортає його. */
function isValid(form) {
  if (form.checkValidity()) return true;
  for (let el = form.querySelector('input:invalid, textarea:invalid'); el; el = el.parentElement) if (el.tagName === 'DETAILS') el.open = true;
  form.reportValidity();
  return false;
}

/** Кнопка «Редагувати» відкриває конфігуратор файлу налаштувань. */
const editButton = (name, url, enabled) => h('button', { type: 'button', class: 'link', 'aria-label': tr`Редагувати ${name}`, onclick: e => run(e.currentTarget, () => editConfig(name, url, enabled)) }, tr('Редагувати'));

async function editConfig(name, url, enabled) {
  let file = await api('GET', url);
  let text, root, fields;
  let dirty = false;
  const content = h('div', { class: 'config-body' });
  const search = h('div', { class: 'grow' });
  const live = enabled && current()?.state === 'running';
  const leave = () => !dirty || confirm(tr('Закрити без збереження змін?'));
  const mode = h('button', { type: 'button', onclick: () => {
    if (root) { if (!isValid(form)) return; if (dirty) text = config.stringify(root); return showText(); }
    showFields(true);
  } });
  const save = h('button', { type: 'submit', class: 'primary' }, tr('Зберегти'));
  const changed = () => { dirty = true; save.disabled = false; };
  const pick = file.files?.length > 1 && h('select', { 'aria-label': tr('Файл'), onchange: async () => {
    if (!leave()) { pick.value = file.file; return; }
    const next = await run(pick, () => api('GET', `${url}?file=${encodeURIComponent(pick.value)}`));
    if (next) { file = next; open(); } else pick.value = file.file;
  } }, file.files.map(f => h('option', { value: f }, f)));

  function showText(why) {
    root = null;
    mode.textContent = tr('Показати поля');
    const area = h('textarea', { rows: 20, spellcheck: false, value: text, 'aria-label': tr`Налаштування ${name}`, oninput: () => { text = area.value; changed(); } });
    search.replaceChildren();
    content.replaceChildren(area, why ?? '');
  }
  function showFields(asked) {
    try { root = config.parse(text); if (!root.items) throw new SyntaxError('1'); }
    catch (e) {
      if (asked) toast(tr`Не вдалося показати поля: перевірте рядок ${e.message}.`, true);
      return showText(h('p', { class: 'small dim' }, tr`Поля недоступні, бо рядок ${e.message} містить коментар або помилку. Виправте його й натисніть «Показати поля».`));
    }
    mode.textContent = tr('Показати текст');
    fields = config.form(h, root, changed);
    search.replaceChildren(fields.filter);
    content.replaceChildren(fields.body);
  }
  function open() { text = file.text; dirty = false; save.disabled = true; showFields(false); }

  const form = h('form', { class: 'stack', noValidate: true, onsubmit: async e => {
    e.preventDefault();
    if (!isValid(form)) return;
    const r = await run(save, () => api('PUT', url, { file: file.file, text: root ? config.stringify(root) : text }));
    if (!r) return;
    dirty = false;
    d.close();
    toast(live ? tr`${name}: збережено й перезавантажено` : tr`${name}: збережено`);
  } }, h('h3', {}, tr`Налаштування ${name}`),
  h('div', { class: 'row config-top' }, pick, search, mode),
  content,
  h('div', { class: 'row spread' }, h('span', { class: 'small dim' }, live ? tr('Після збереження плагін перезавантажиться з новими налаштуваннями.') : tr('Зміни почнуть діяти, коли плагін запуститься.')),
    h('div', { class: 'row' }, h('button', { type: 'button', onclick: () => { if (leave()) d.close(); } }, tr('Скасувати')), save)));
  const d = openDialog(form);
  d.classList.add('wide');
  d.addEventListener('cancel', e => { if (!leave()) e.preventDefault(); });
  open();
}

// Поки моди обробляються по черзі, іншу дію з ними почати не можна.
let modsBusy = false;
let modsRuns = 0;

function drawPlugins(s, body) {
  const url = `/servers/${s.id}/plugins`;
  // Harmony працює і без uMod. Зміна стану сервера оновлює лише цей блок, щоб не губити пошук.
  const harmony = h('div');
  let state;
  shell.tick = () => {
    const now = current();
    if (!now || modsBusy && state) return;
    const next = `${now.state} ${modsRuns}`;
    if (next === state) return;
    state = next;
    harmony.replaceChildren();
    drawHarmony(now, harmony);
  };
  if (!s.oxideVersion) return body.append(harmony);
  const mine = h('div', { class: 'list' });
  const found = h('div', { class: 'list' });
  let installed = [];

  async function load() {
    try { installed = await api('GET', url); } catch (e) { return toast(e.message, true); }
    mine.replaceChildren(...(installed.length ? installed.map(p => h('div', { class: p.enabled ? 'item' : 'item off' },
      h('div', {}, h('b', {}, p.title), h('div', { class: 'small dim' }, [p.version && tr`Версія ${p.version}`, p.author, !p.enabled && tr('вимкнено')].filter(Boolean).join(', '))),
      h('div', { class: 'row' },
        editButton(p.title, `${url}/${p.name}/config`, p.enabled),
        h('button', { class: 'switch', role: 'switch', 'aria-checked': String(p.enabled), 'aria-label': tr`${p.title}: увімкнено`, title: p.enabled ? tr('Вимкнути') : tr('Увімкнути'), onclick: e => run(e.currentTarget, async () => { await api('POST', `${url}/${p.name}/${p.enabled ? 'disable' : 'enable'}`); await load(); }) }),
        h('button', { class: 'link danger', onclick: () => confirmRemove(p) }, tr('Видалити'))))) : [h('p', { class: 'dim' }, tr('Плагінів ще немає. Знайдіть потрібний на uMod або завантажте свій файл .cs.'))]));
  }

  function confirmRemove(p) {
    const ok = act(tr('Видалити'), 'danger', async () => { await api('DELETE', `${url}/${p.name}`); d.close(); await load(); }, tr('Плагін видалено'));
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr`Видалити плагін «${p.title}»?`), h('p', {}, tr('Його конфіг і дані залишаться на диску.')),
      h('div', { class: 'row' }, ok, h('button', { onclick: () => d.close() }, tr('Скасувати')))));
  }

  const query = h('input', { type: 'search', placeholder: tr('Наприклад, kits'), 'aria-label': tr('Пошук на uMod') });
  const searchButton = h('button', {}, tr('Знайти'));
  async function search(page) {
    searchButton.disabled = true;
    try {
      const r = await api('GET', `/plugins/search?q=${encodeURIComponent(query.value.trim())}&page=${page}`);
      const rows = r.items.map(p => {
        const have = installed.find(i => i.name === p.name);
        const ready = () => h('span', { class: 'dim' }, tr('Встановлено'));
        const button = have?.version === p.version ? ready() : act(have ? tr('Оновити') : tr('Встановити'), '', async () => { await api('POST', `${url}/umod/${p.slug}`); await load(); button.replaceWith(ready()); }, tr`${p.title}: встановлено`);
        return h('div', { class: 'item' }, h('div', {}, h('a', { href: p.url.startsWith('https://umod.org/') ? p.url : null, target: '_blank', rel: 'noopener' }, h('b', {}, p.title)),
          h('div', { class: 'small' }, p.description), h('div', { class: 'small dim' }, tr`Версія ${p.version}, ${p.author}, завантажень ${p.downloads}`)), button);
      });
      if (page === 1) found.replaceChildren(...(rows.length ? rows : [h('p', { class: 'dim' }, tr('Нічого не знайдено. Спробуйте інше слово англійською.'))]));
      else { found.lastChild.remove(); found.append(...rows); }
      if (r.page < r.lastPage) found.append(h('div', {}, h('button', { onclick: () => search(page + 1) }, tr('Показати ще'))));
    } catch (e) { toast(e.message, true); }
    finally { searchButton.disabled = false; }
  }

  const file = h('input', {
    type: 'file', accept: '.cs', multiple: true, hidden: true,
    async onchange() {
      for (const f of file.files) await run(null, () => api('POST', `${url}/upload/${encodeURIComponent(f.name)}`, f), tr`${f.name}: завантажено`);
      file.value = '';
      load();
    },
  });
  body.append(h('div', { class: 'split' },
    h('div', { class: 'stack' }, h('section', { class: 'card stack' }, h('div', { class: 'row spread' }, h('h3', {}, tr('На сервері')), h('button', { onclick: () => file.click() }, icon('upload'), tr('Завантажити .cs')), file), mine), harmony),
    h('section', { class: 'card stack' }, h('h3', {}, tr('Каталог uMod')),
      h('form', { class: 'search', onsubmit: e => { e.preventDefault(); search(1); } }, query, searchButton), found)));
  load().then(() => search(1));
}

// ---- Harmony ----

function drawHarmony(s, body) {
  const url = `/servers/${s.id}/harmony`;
  const notReady = s.state === 'notInstalled' || s.state === 'installing';
  const blocked = notReady || modsBusy;
  const running = s.state === 'running';
  const list = h('div', { class: 'list', inert: modsBusy });
  const bar = h('div', { class: 'row bulk' });
  const failures = h('div', { class: 'stack', role: 'alert' });
  const head = h('div', { class: 'row spread' });
  const picked = new Set();
  let mods = [];
  const check = act(tr('Перевірити оновлення'), '', () => loadUpdates(true), null, 'update');

  async function loadUpdates(fresh) {
    const updates = await api('GET', `${url}/updates${fresh ? '?fresh=true' : ''}`);
    for (const u of updates) {
      const slot = [...list.querySelectorAll('[data-mod]')].find(x => x.dataset.mod === u.name);
      slot?.replaceChildren(h('div', { class: u.error ? 'small bad' : 'small dim' }, `${u.repo}: `, trServer(u.error) ?? (u.available ? tr`є версія ${u.version}` : tr('остання версія'))),
        u.available ? act(tr('Оновити'), 'primary', async () => { try { await api('POST', `${url}/${u.name}/update`); } finally { await load(); } }, tr`${u.name}: оновлено`) : '');
    }
  }

  function installFromGitHub() {
    const repo = h('input', { type: 'text', required: true, spellcheck: false, placeholder: tr('власник/назва'), value: update?.repo && !list.querySelector('[data-mod="Kits"]') ? update.repo : '' });
    const files = h('div', { class: 'stack' });
    const install = async (value, file) => {
      files.inert = true;
      try {
        const r = await api('POST', `${url}/github`, { repo: value, file });
        if (r.choices) {
          button.hidden = true; // далі вибирають зі списку
          return files.replaceChildren(h('p', {}, tr('Виберіть мод або встановіть усі. Якщо на сервері вже є плагіни uMod з такими самими назвами, спершу видаліть їх.')),
            h('div', {}, act(tr`Встановити всі (${r.choices.length})`, 'primary', () => installAll(value, r.choices))),
            h('div', { class: 'row' }, r.choices.map(c => act(c, '', () => install(value, c)))));
        }
        d.close();
        toast(`${r.name}: ${r.live ? tr('завантажено й підключено') : tr('завантажено')}`);
      } finally { files.inert = false; load(); }
    };
    // Помилка одного мода не зупиняє решту, а закрите вікно зупиняє.
    const installAll = async (value, all) => {
      const status = h('p', { role: 'status' });
      const failed = [];
      let done = 0;
      repo.disabled = modsBusy = true;
      files.replaceChildren(status);
      for (const [i, c] of all.entries()) {
        if (!d.open) break;
        status.textContent = tr`Встановлення ${i + 1} з ${all.length}: ${c}`;
        try { await api('POST', `${url}/github`, { repo: value, file: c }); done++; }
        catch (e) { failed.push(h('p', { class: 'small bad' }, `${c}: ${e.message}`)); }
      }
      repo.disabled = button.hidden = false;
      finish();
      toast(tr`Встановлено модів: ${done}`);
      if (failed.length) files.replaceChildren(h('p', {}, tr`Не вдалося встановити: ${failed.length}`), ...failed); else d.close();
    };
    const button = h('button', { class: 'primary' }, tr('Встановити'));
    repo.oninput = () => { button.hidden = false; files.replaceChildren(); };
    const d = openDialog(h('form', { class: 'stack', onsubmit: e => { e.preventDefault(); run(button, () => install(repo.value)); } },
      h('h3', {}, tr('Встановити з GitHub')),
      h('label', { class: 'field' }, h('span', {}, tr('Репозиторій GitHub')), repo, h('span', { class: 'small dim' }, tr('Панель візьме файл .dll з останнього випуску й далі стежитиме за оновленнями.'))),
      files, h('div', { class: 'row' }, button, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  function editSource(m) {
    const slot = [...list.querySelectorAll('[data-mod]')].find(x => x.dataset.mod === m.name);
    const repo = h('input', { type: 'text', spellcheck: false, placeholder: tr('власник/назва'), value: slot.textContent.split(':')[0] });
    const button = h('button', { class: 'primary' }, tr('Зберегти'));
    const d = openDialog(h('form', { class: 'stack', onsubmit: e => { e.preventDefault(); run(button, async () => { await api('POST', `${url}/${m.name}/source`, { repo: repo.value }); d.close(); await load(); }); } },
      h('h3', {}, tr`Звідки оновлювати ${m.name}`),
      h('label', { class: 'field' }, h('span', {}, tr('Репозиторій GitHub')), repo, h('span', { class: 'small dim' }, tr`В останньому випуску має бути файл ${m.name}.dll. Порожнє поле вимикає оновлення.`)),
      h('div', { class: 'row' }, button, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  /** Панель дій над вибраними модами. */
  function drawBar() {
    if (modsBusy) return;
    const chosen = mods.filter(m => picked.has(m.name));
    const button = (label, cls, targets, action, why) => h('button', { type: 'button', class: cls, disabled: !targets.length, title: why || '', onclick: () => action(targets) }, label);
    bar.hidden = !mods.length;
    bar.replaceChildren(
      h('label', { class: 'check' }, h('input', {
        type: 'checkbox', disabled: blocked, checked: chosen.length > 0 && chosen.length === mods.length, indeterminate: chosen.length > 0 && chosen.length < mods.length,
        onchange: e => { picked.clear(); if (e.currentTarget.checked) mods.forEach(m => picked.add(m.name)); for (const x of list.querySelectorAll('[data-pick]')) x.checked = picked.has(x.dataset.pick); drawBar(); bar.querySelector('input').focus(); },
      }), chosen.length ? tr`Вибрано: ${chosen.length}` : tr('Вибрати всі')),
      ...(chosen.length ? [
        button(tr('Перезавантажити'), '', running ? chosen.filter(m => m.enabled && m.isMod) : [], t => bulk(t, m => api('POST', `${url}/${m.name}/reload`)), !running && tr('Перезавантажити можна лише ввімкнений мод, коли сервер працює.')),
        button(tr('Увімкнути'), '', chosen.filter(m => !m.enabled), t => bulk(t, m => api('POST', `${url}/${m.name}/enable`))),
        button(tr('Вимкнути'), '', chosen.filter(m => m.enabled), t => bulk(t, m => api('POST', `${url}/${m.name}/disable`))),
        button(tr('Видалити'), 'danger', chosen, confirmRemoveMany),
      ] : []));
  }

  /** Виконує дію по черзі. Помилка одного мода не зупиняє решту. */
  async function bulk(targets, action) {
    const failed = [];
    const status = h('span', { role: 'status' });
    bar.replaceChildren(status);
    failures.replaceChildren();
    modsBusy = list.inert = head.inert = true;
    for (const [i, m] of targets.entries()) {
      status.textContent = `${i + 1} / ${targets.length}: ${m.name}`;
      try { await action(m); } catch (e) { failed.push(h('p', { class: 'small bad' }, `${m.name}: ${e.message}`)); }
    }
    list.inert = head.inert = false;
    failures.replaceChildren(...failed);
    toast(tr`Готово: ${targets.length - failed.length} з ${targets.length}`, failed.length > 0);
    await finish();
  }

  /** Якщо сторінку тим часом перемалювали, її список оновить shell.tick. */
  function finish() {
    modsBusy = false;
    if (bar.isConnected) return load();
    modsRuns++;
    shell?.tick?.();
  }

  function confirmRemoveMany(targets) {
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr`Видалити вибрані моди (${targets.length})?`), h('p', {}, targets.map(m => m.name).join(', ')),
      h('div', { class: 'row' }, h('button', { type: 'button', class: 'danger', onclick: () => { d.close(); bulk(targets, m => api('DELETE', `${url}/${m.name}`)); } }, tr('Видалити')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  async function load() {
    try { mods = await api('GET', url); } catch (e) { drawBar(); return toast(e.message, true); }
    for (const name of picked) if (!mods.some(m => m.name === name)) picked.delete(name);
    drawBar();
    list.replaceChildren(...(mods.length ? mods.map(m => h('div', { class: m.enabled ? 'item pickable' : 'item pickable off' },
      h('input', { type: 'checkbox', disabled: blocked, checked: picked.has(m.name), 'data-pick': m.name, 'aria-label': m.name, onchange: e => { if (e.currentTarget.checked) picked.add(m.name); else picked.delete(m.name); drawBar(); } }),
      h('div', {}, h('b', {}, m.name), h('div', { class: 'small dim' }, [m.version && tr`Версія ${m.version}`, !m.isMod && tr('допоміжна бібліотека'), !m.enabled && tr('вимкнено')].filter(Boolean).join(', ')), h('div', { class: 'row', 'data-mod': m.name })),
      h('div', { class: 'row' },
        m.isMod && editButton(m.name, `${url}/${m.name}/config`, m.enabled),
        h('button', { class: 'link', onclick: () => editSource(m) }, 'GitHub'),
        h('button', { class: 'switch', role: 'switch', disabled: blocked, 'aria-checked': String(m.enabled), 'aria-label': tr`${m.name}: увімкнено`, title: m.enabled ? tr('Вимкнути') : tr('Увімкнути'), onclick: e => run(e.currentTarget, async () => { try { await api('POST', `${url}/${m.name}/${m.enabled ? 'disable' : 'enable'}`); } finally { await load(); } }) }),
        h('button', { class: 'link danger', onclick: () => confirmRemove(m) }, tr('Видалити'))))) : [h('p', { class: 'dim' }, tr('Harmony-модів ще немає. Завантажте файл .dll або встановіть мод з GitHub.'))]));
    check.hidden = !mods.length;
    loadUpdates(false).catch(() => { /* без інтернету список усе одно працює */ });
  }

  function confirmRemove(m) {
    const ok = act(tr('Видалити'), 'danger', async () => { await api('DELETE', `${url}/${m.name}`); d.close(); await load(); }, tr('Мод видалено'));
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr`Видалити мод «${m.name}»?`),
      h('div', { class: 'row' }, ok, h('button', { onclick: () => d.close() }, tr('Скасувати')))));
  }

  const file = h('input', {
    type: 'file', accept: '.dll', multiple: true, hidden: true,
    async onchange() {
      for (const f of file.files) {
        const r = await run(null, () => api('POST', `${url}/upload/${encodeURIComponent(f.name)}`, f));
        if (r) toast(`${f.name}: ${r.live ? tr('завантажено й підключено') : tr('завантажено')}`);
      }
      file.value = '';
      load();
    },
  });
  head.append(h('h3', {}, tr('Harmony-моди')), h('div', { class: 'row' }, check, h('button', { disabled: blocked, onclick: installFromGitHub }, tr('Встановити з GitHub')),
      h('button', { class: 'primary', disabled: blocked, onclick: () => file.click() }, icon('upload'), tr('Завантажити .dll'))), file);
  body.append(card(head,
    h('p', {}, tr('Rust підтримує ці моди сам, uMod для них не потрібен.')),
    h('p', { class: 'dim' }, notReady ? tr('Моди можна додати, коли сервер буде встановлено.') : running ? tr('Сервер працює, тому зміни діють одразу. Результат видно в консолі.') : tr('Зміни почнуть діяти після запуску сервера.')),
    bar, failures, list,
    h('p', { class: 'notice' }, tr('Файл .dll має повний доступ до цього ПК. Завантажуйте моди лише від авторів, яким довіряєте. Після оновлення Rust мод може потребувати нової версії.'))));
  load();
}

// ---- Оновлення ----

Object.assign(ui, {
  refresh: async () => { if (shell) await refresh(); },
  signIn: () => { if (shell || !root.firstChild) showGate(); }, // кілька відмов поспіль не мають стирати вже введене
  overview: () => data,
  server: () => current(),
  onTick: fn => { shell.tick = fn; },
  onLeave: fn => { cleanup = fn; },
});

let refreshing = null;
function refresh() { return refreshing ??= doRefresh().finally(() => { refreshing = null; }); }
async function doRefresh() {
  data = await api('GET', '/overview');
  if (!ui.user) return; // тим часом вийшли з панелі
  if (isAdmin() && Date.now() - checkedAt > 3600000) { checkedAt = Date.now(); checkUpdate().catch(() => { /* немає інтернету */ }); }
  if (!shell) buildShell();
  renderNav(); renderMain();
}

window.addEventListener('hashchange', () => { if (data && shell) { shell.nav.classList.remove('open'); renderNav(); renderMain(); } });

await enter();

let offline = false;
setInterval(async () => {
  if (!shell || document.hidden) return;
  try { await refresh(); offline = false; }
  catch (e) { if (!offline && shell) toast(e.message, true); offline = true; }
}, 2000);
