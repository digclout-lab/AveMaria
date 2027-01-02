import { lang, tr } from './i18n.js';
import { act, api, card, h, openDialog, run, toast, ui } from './ui.js';

const RELOAD_MS = 4000; // кожне оновлення це запити до гри, частіше не потрібно
const ROLES = { owner: tr('Адміністратор'), moderator: tr('Модератор') };
const TERMS = { '': tr('Назавжди'), 1: tr('1 година'), 12: tr('12 годин'), 24: tr('1 день'), 72: tr('3 дні'), 168: tr('7 днів'), 720: tr('30 днів'), 2160: tr('90 днів'), 8760: tr('1 рік') };

/** SteamID із цифр або з посилання на профіль. */
const steamId = text => text.match(/(?<!\d)7656119\d{10}(?!\d)/)?.[0];
const profile = id => h('a', { href: `https://steamcommunity.com/profiles/${id}`, target: '_blank', rel: 'noopener' }, id);
/** Чуже імʼя: bdi не дає знакам письма справа наліво переставити сусідній текст. */
const nick = name => h('bdi', {}, name || tr('Без імені'));
const date = unix => new Date(unix * 1000).toLocaleString(lang, { dateStyle: 'medium', timeStyle: 'short' });
const online = seconds => seconds < 3600 ? tr`${Math.floor(seconds / 60)} хв` : tr`${Math.floor(seconds / 3600)} год ${Math.floor(seconds % 3600 / 60)} хв`;

/** Оновлює рядки на місці: кнопка під курсором чи з фокусом лишається тим самим вузлом. */
function sync(box, rows, items, build) {
  const wanted = items.map(item => {
    let row = rows.get(item.steamId);
    if (!row) rows.set(item.steamId, row = build(item));
    row.update(item);
    return row.el;
  });
  for (const [id, row] of rows) if (!wanted.includes(row.el)) { row.el.remove(); rows.delete(id); }
  wanted.forEach((el, i) => { if (box.children[i] !== el) box.insertBefore(el, box.children[i] ?? null); });
}

/** Вкладка «Гравці». */
export function drawPlayers(s, body) {
  const url = `/servers/${s.id}/players`;
  const admin = ui.user?.role !== 'moderator';
  let view = null, state = null, loadedAt = 0, loading = false, chatKey = '';
  const list = () => ({ box: h('div'), rows: new Map(), count: h('span', { class: 'dim' }), note: h('p', { class: 'dim' }) });
  const players = list(), bans = list(), staff = list();

  const search = h('input', { type: 'search', placeholder: tr('Імʼя або SteamID'), 'aria-label': tr('Пошук гравця'), oninput: () => render() });
  const text = h('input', { required: true, maxLength: 500, placeholder: tr('Повідомлення всім гравцям'), 'aria-label': tr('Повідомлення всім гравцям'), autocomplete: 'off' });
  const send = h('button', { class: 'primary' }, tr('Надіслати'));
  const lines = h('div', { class: 'chat', tabIndex: 0, role: 'log', 'aria-label': tr('Останні повідомлення') });
  const chat = card(h('h3', {}, tr('Чат')), lines, h('form', {
    class: 'search',
    onsubmit: e => { e.preventDefault(); run(send, async () => { await api('POST', `${url}/say`, { text: text.value }); text.value = ''; await load(); }); },
  }, text, send));
  chat.hidden = true;
  players.note.textContent = tr('Завантаження…');

  body.append(search,
    card(h('div', { class: 'row' }, h('h3', {}, tr('Гравці онлайн')), players.count), players.note, players.box),
    chat,
    card(h('div', { class: 'row spread' }, h('div', { class: 'row' }, h('h3', {}, tr('Заблоковані')), bans.count),
      h('button', { onclick: () => ban() }, tr('Заблокувати за SteamID'))), bans.note, bans.box),
    card(h('div', { class: 'row spread' }, h('div', { class: 'row' }, h('h3', {}, tr('Права у грі')), staff.count),
      admin && h('button', { onclick: () => rights() }, tr('Дати права'))),
    h('p', { class: 'small dim' }, tr('На запущеному сервері права діють одразу. Якщо команди адміністратора не працюють, гравцеві треба перезайти.')), staff.note, staff.box));

  async function load() {
    if (loading) return;
    loading = true;
    try {
      view = await api('GET', url);
      render();
      if (admin) drawChat(view.online ? await api('GET', `${url}/chat`) : []);
    } catch (e) { if (!view) players.note.textContent = e.message; } // запис про збій звʼязку вже показує сама сторінка
    finally { loading = false; loadedAt = Date.now(); }
  }

  ui.onTick(() => {
    const now = ui.server()?.state;
    if (now === state && Date.now() - loadedAt < RELOAD_MS) return;
    state = now;
    load();
  });

  function render() {
    if (!view) return;
    const q = search.value.trim().toLowerCase();
    const found = steamId(q) ?? q;
    const show = (part, all, empty, build) => {
      const items = all.filter(p => p.name.toLowerCase().includes(q) || p.steamId.includes(found)).sort((a, b) => a.name.localeCompare(b.name) || a.steamId.localeCompare(b.steamId));
      part.count.textContent = all.length || '';
      part.note.textContent = items.length ? '' : all.length ? tr('Нікого не знайдено.') : empty;
      part.note.hidden = !part.note.textContent;
      sync(part.box, part.rows, items, build);
    };
    show(players, view.online ?? [], view.online ? tr('Зараз на сервері нікого немає.') : tr('Гравців видно, коли сервер працює. Бани й права можна змінювати й на зупиненому сервері.'), playerRow);
    show(bans, view.bans, tr('Заблокованих гравців немає.'), banRow);
    show(staff, view.staff, tr('Прав адміністратора чи модератора поки ніхто не має.'), staffRow);
    chat.hidden = !admin || !view.online;
  }

  function drawChat(messages) {
    const key = JSON.stringify(messages);
    if (key === chatKey) return;
    chatKey = key;
    const stick = lines.scrollHeight - lines.scrollTop - lines.clientHeight < 40;
    lines.replaceChildren(...(messages.length ? messages.map(m => h('div', {},
      h('time', { class: 'dim' }, new Date(m.time * 1000).toLocaleTimeString(lang, { timeStyle: 'short' })), ' ',
      h('b', {}, m.server ? tr('Сервер') : nick(m.name)), ' ', h('bdi', {}, m.text))) : [h('span', { class: 'dim' }, tr('Повідомлень ще немає.'))]));
    if (stick) requestAnimationFrame(() => { lines.scrollTop = lines.scrollHeight; });
  }

  // ---- Рядки ----

  function row(buttons) {
    const name = h('b'), badge = h('span', { class: 'badge', hidden: true }), info = h('div', { class: 'small dim' });
    return { name, badge, info, el: h('div', { class: 'item' }, h('div', {}, h('div', { class: 'row' }, name, badge), info), h('div', { class: 'row' }, buttons)) };
  }

  function playerRow({ steamId: id, bot }) {
    let p;
    const address = h('span', { class: 'address' });
    const ip = h('button', { class: 'link', onclick: e => address.textContent ? address.textContent = ''
      : run(e.currentTarget, async () => { address.textContent = `IP ${(await api('GET', `${url}/${id}/address`)).address}`; }) }, 'IP');
    const r = row(bot ? [] : [admin && ip, admin && h('button', { class: 'link', onclick: () => rights(p) }, tr('Права гравця')),
      h('button', { class: 'link', onclick: () => kick(p) }, tr('Вигнати')), h('button', { class: 'link danger', onclick: () => ban(p) }, tr('Заблокувати'))]);
    const facts = h('span'), owner = h('div');
    r.info.append(bot ? id : profile(id), ' ', facts, address, owner);
    r.update = next => {
      p = next;
      r.name.replaceChildren(nick(p.name));
      const role = view.staff.find(m => m.steamId === id)?.role;
      r.badge.hidden = !role && !p.muted && !bot;
      r.badge.textContent = [ROLES[role], p.muted && tr('без чату'), bot && tr('бот')].filter(Boolean).join(', ');
      facts.textContent = [tr`пінг ${p.ping}`, tr`на сервері ${online(p.seconds)}`, tr`здоровʼя ${Math.round(p.health)}`, tr`порушення ${Math.round(p.violations)}`].join(', ');
      if (p.owner && !owner.firstChild) owner.append(tr('Сімейний доступ, гра належить'), ' ', profile(p.owner));
    };
    return r;
  }

  function banRow({ steamId: id }) {
    const r = row([act(tr('Розблокувати'), 'link', async () => { await api('POST', `${url}/${id}/unban`); await load(); }, tr('Гравця розблоковано'))]);
    const facts = h('span');
    r.info.append(profile(id), ' ', facts);
    r.update = b => {
      r.name.replaceChildren(nick(b.name));
      facts.replaceChildren(b.expires ? tr`до ${date(b.expires)}` : tr('назавжди'), ...(b.reason ? [', ', h('bdi', {}, b.reason)] : []));
    };
    return r;
  }

  function staffRow({ steamId: id }) {
    let p;
    const r = row(admin ? [h('button', { class: 'link', onclick: () => rights(p) }, tr('Змінити')), h('button', { class: 'link danger', onclick: () => remove(p) }, tr('Забрати права'))] : []);
    r.info.append(profile(id));
    r.badge.hidden = false;
    r.update = next => { p = next; r.name.replaceChildren(nick(p.name)); r.badge.textContent = ROLES[p.role]; };
    return r;
  }

  // ---- Діалоги ----

  const field = (label, input, hint) => h('label', { class: 'field' }, h('span', {}, label), input, hint && h('span', { class: 'small dim' }, hint));
  const select = (options, value) => h('select', {}, Object.entries(options).map(([k, v]) => h('option', { value: k, selected: k === value }, v)));
  const reasonInput = () => h('input', { maxLength: 200, autocomplete: 'off' });

  function ask(title, label, cls, content, action, done) {
    const ok = h('button', { class: cls }, label);
    const d = openDialog(h('form', { class: 'stack', onsubmit: e => { e.preventDefault(); run(ok, async () => { await action(); d.close(); await load(); }, done); } },
      h('h3', {}, title), content, h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  /** Поля SteamID та імені для гравця, якого немає у списку. */
  function who(p) {
    if (p) return { fields: h('p', {}, h('b', {}, nick(p.name)), ' ', h('span', { class: 'dim' }, p.steamId)), id: () => p.steamId, name: () => p.name };
    const id = h('input', { required: true, autocomplete: 'off', placeholder: '76561198…' }), name = h('input', { maxLength: 200, autocomplete: 'off' });
    return {
      fields: h('div', { class: 'fields' }, field('SteamID', id, tr('17 цифр або посилання на профіль із цифрами')), field(tr('Імʼя'), name, tr('Для себе, можна не заповнювати'))),
      id: () => steamId(id.value) ?? (() => { throw new Error(tr('SteamID має 17 цифр і починається з 7656119.')); })(),
      name: () => name.value,
    };
  }

  function kick(p) {
    const reason = reasonInput();
    ask(tr('Вигнати гравця?'), tr('Вигнати'), 'danger', [who(p).fields, field(tr('Причина'), reason, tr('Її побачить гравець')),
      h('p', { class: 'dim' }, tr('Гравець зможе одразу зайти знову. У чаті зʼявиться повідомлення про це.'))],
    () => api('POST', `${url}/${p.steamId}/kick`, { reason: reason.value }), tr('Гравця вигнано'));
  }

  function ban(p) {
    const target = who(p), reason = reasonInput(), term = select(TERMS, '');
    ask(tr('Заблокувати гравця?'), tr('Заблокувати'), 'danger', [target.fields,
      h('div', { class: 'fields' }, field(tr('Причина'), reason, tr('Її побачить гравець')), field(tr('Строк'), term)),
      p?.owner && h('p', { class: 'notice' }, tr('Гравець грає через сімейний доступ. Гра заблокує і власника цієї копії.'))],
    () => api('POST', `${url}/${target.id()}/ban`, { name: target.name(), reason: reason.value, hours: term.value ? Number(term.value) : null }), tr('Гравця заблоковано'));
  }

  function rights(p) {
    const now = p && view.staff.find(m => m.steamId === p.steamId)?.role;
    const target = who(p), role = select(ROLES, now ?? 'moderator');
    ask(tr('Права у грі'), tr('Зберегти'), 'primary', [target.fields, field(tr('Роль'), role),
      h('p', { class: 'dim' }, tr('Адміністратор може виконувати команди сервера просто у грі. Модератор має ті самі команди, але не може призначати адміністраторів. Давайте права лише тим, кому довіряєте.'))],
    () => api('POST', `${url}/${target.id()}/role`, { name: target.name(), role: role.value }), tr('Права збережено'));
  }

  function remove(p) {
    ask(tr('Забрати права?'), tr('Забрати права'), 'danger', [who(p).fields, h('p', {}, tr('Гравець лишиться на сервері як звичайний гравець.'))],
      () => api('POST', `${url}/${p.steamId}/role`, { role: null }), tr('Права забрано'));
  }
}
