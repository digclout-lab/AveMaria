import { icon } from './charts.js';
import { tr } from './i18n.js';
import { act, api, card, h, openDialog, run, toast, ui } from './ui.js';

const same = (a, b) => a.toLowerCase() === b.toLowerCase();
const has = (list, value) => list.some(x => same(x, value));
const isId = text => /^7656\d{13}$/.test(text);
const userName = u => u.name || u.id;

/** Групує дозволи за плагіном: частина до першої крапки. Дозволи, яких уже ніхто не реєструє, лишаються, щоб їх можна було забрати. */
export function byPlugin(known, owned, titles = {}) {
  const plugins = new Map(), names = new Set(known.map(p => p.toLowerCase()));
  for (const permission of [...known, ...owned.filter(p => !names.has(p.toLowerCase()))]) {
    const key = permission.split('.')[0].toLowerCase();
    if (!plugins.has(key)) plugins.set(key, { key, title: key === 'oxide' ? 'uMod' : titles[key] ?? permission.split('.')[0], permissions: [] });
    plugins.get(key).permissions.push(permission);
  }
  return [...plugins.values()].sort((a, b) => (a.key === 'oxide') - (b.key === 'oxide') || a.title.localeCompare(b.title));
}

/** Дозволи, які група має від батьківських: дозвіл → імʼя групи. */
export function inherited(groups, names) {
  const result = new Map(), seen = new Set();
  for (let queue = [...names]; queue.length;) {
    const group = groups.find(g => same(g.name, queue[0]));
    queue.shift();
    if (!group || seen.has(group.name)) continue;
    seen.add(group.name);
    for (const p of group.permissions) if (!result.has(p.toLowerCase())) result.set(p.toLowerCase(), group.name);
    if (group.parent) queue.push(group.parent);
  }
  return result;
}

/** Вкладка «Права» (лише з uMod). */
export function drawPermissions(s, body) {
  const url = `/servers/${s.id}/permissions`;
  let data = null, mode = 'groups', group = 'default', user = null, state = null;

  ui.onTick(() => {
    const next = ui.server()?.state;
    if (next === state) return;
    const was = state;
    state = next;
    if (next === 'running') load();
    else if (was === null || was === 'running' || !data) { data = null; body.replaceChildren(card(h('h3', {}, tr('Права uMod')), h('p', { class: 'dim' }, tr('Дозволи видає сам uMod, тому сервер має працювати. Запустіть його, і тут зʼявляться групи та дозволи плагінів.')))); }
  });

  async function load() {
    if (!data) body.replaceChildren(h('p', { class: 'dim' }, tr('Завантаження…')));
    try { data = await api('GET', url); }
    catch (e) { body.replaceChildren(card(h('p', { class: 'notice bad' }, e.message), h('div', {}, h('button', { type: 'button', onclick: load }, tr('Спробувати ще раз'))))); return; }
    if (state === 'running') draw();
  }

  function draw() {
    if (!data.groups.some(g => g.name === group)) group = data.groups[0]?.name;
    const tab = (key, label) => h('button', { type: 'button', 'aria-pressed': String(mode === key), onclick: () => { mode = key; draw(); } }, label);
    body.replaceChildren(
      h('div', { class: 'row spread' }, h('div', { class: 'tabs levels perm-modes' }, tab('groups', tr('Групи')), tab('users', tr('Гравці'))),
        h('button', { type: 'button', onclick: e => run(e.currentTarget, load) }, tr('Оновити'))),
      mode === 'groups' ? groupsView() : usersView());
  }

  // ---- Групи ----

  function groupsView() {
    const current = data.groups.find(g => g.name === group);
    return h('div', { class: 'perm-split' },
      card(h('div', { class: 'row spread' }, h('h3', {}, tr('Групи')), h('button', { type: 'button', onclick: createGroup }, icon('add'), tr('Створити'))),
        h('div', { class: 'perm-groups' }, data.groups.map(g => h('button', { type: 'button', 'aria-pressed': String(g === current), onclick: () => { group = g.name; draw(); } },
          h('b', {}, g.name), g.title && !same(g.title, g.name) && h('span', { class: 'dim' }, g.title),
          h('span', { class: 'small dim' }, tr`Гравців: ${g.members}. Дозволів: ${g.permissions.length}.`))))),
      current && h('div', { class: 'stack' }, groupCard(current), permissionsCard(current, 'group', current.name, current.parent ? [current.parent] : []), membersCard(current)));
  }

  function groupCard(g) {
    const title = h('input', { value: g.title, maxLength: 60 });
    const parent = h('select', {}, h('option', { value: '' }, tr('Немає')), data.groups.filter(x => x !== g).map(x => h('option', { value: x.name, selected: same(x.name, g.parent) }, x.name)));
    const save = h('button', { class: 'primary' }, tr('Зберегти'));
    const fixed = ['default', 'admin'].includes(g.name.toLowerCase());
    return h('form', {
      class: 'card stack',
      onsubmit(e) {
        e.preventDefault();
        run(save, async () => { await api('PUT', `${url}/groups/${encodeURIComponent(g.name)}`, { title: title.value.trim(), parent: parent.value }); await load(); }, tr('Групу збережено'));
      },
    },
    h('h3', {}, tr`Група «${g.name}»`),
    same(g.name, 'default') && h('p', { class: 'dim' }, tr('Сюди uMod сам додає кожного гравця. Ці дозволи мають усі.')),
    same(g.name, 'admin') && h('p', { class: 'dim' }, tr('Сюди uMod сам додає адміністраторів сервера.')),
    h('div', { class: 'fields' },
      h('label', { class: 'field' }, h('span', {}, tr('Назва')), title, h('span', { class: 'small dim' }, tr('Деякі плагіни показують її гравцям'))),
      h('label', { class: 'field' }, h('span', {}, tr('Батьківська група')), parent, h('span', { class: 'small dim' }, tr('Група отримує всі її дозволи')))),
    h('div', { class: 'row' }, save, !fixed && h('button', { type: 'button', class: 'danger', onclick: () => deleteGroup(g) }, tr('Видалити групу'))));
  }

  function createGroup() {
    const name = h('input', { required: true, maxLength: 32, pattern: '[A-Za-z0-9][A-Za-z0-9_.\\-]*', autocomplete: 'off', spellcheck: false });
    const title = h('input', { maxLength: 60, autocomplete: 'off' });
    const ok = h('button', { class: 'primary' }, tr('Створити групу'));
    const d = openDialog(h('form', {
      class: 'stack',
      async onsubmit(e) {
        e.preventDefault();
        if (await run(ok, async () => { await api('POST', `${url}/groups`, { name: name.value, title: title.value.trim() }); group = name.value; await load(); }, tr('Групу створено'))) d.close();
      },
    },
    h('h3', {}, tr('Нова група')),
    h('label', { class: 'field' }, h('span', {}, tr('Імʼя')), name, h('span', { class: 'small dim' }, tr('Латинські літери, цифри та знаки _ - . Наприклад, vip. Потім його не змінити'))),
    h('label', { class: 'field' }, h('span', {}, tr('Назва')), title),
    h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  function deleteGroup(g) {
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr`Видалити групу «${g.name}»?`),
      h('p', {}, tr`Зникне сама група, її дозволи (${g.permissions.length}) і членство гравців (${g.members}). Повернути це не можна.`),
      h('div', { class: 'row' },
        act(tr('Видалити групу'), 'danger', async () => { await api('DELETE', `${url}/groups/${encodeURIComponent(g.name)}`); d.close(); await load(); }, tr('Групу видалено')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  function membersCard(g) {
    const change = async (u, on) => {
      await api('POST', `${url}/member`, { group: g.name, user: u.id, on });
      g.members += on ? 1 : -1;
      summary();
      members.reload();
    };
    const members = userSearch(tr('Пошук у групі'), g.name, u => act(tr('Забрати з групи'), 'link danger', () => change(u, false)));
    const add = userSearch(tr('Імʼя або SteamID гравця'), '', u => has(u.groups, g.name) ? h('span', { class: 'small dim' }, tr('Уже в групі'))
      : act(tr('Додати'), 'link', async () => { await change(u, true); add.reload(); }), true);
    return card(h('h3', {}, tr('Гравці групи')), members.node, h('h3', {}, tr('Додати гравця')), add.node);
  }

  // ---- Гравці ----

  /** Поле пошуку зі списком гравців, яких знає uMod. idle: шукати лише після введення. */
  function userSearch(label, inGroup, action, idle) {
    const input = h('input', { type: 'search', placeholder: label, 'aria-label': label, autocomplete: 'off', spellcheck: false });
    const list = h('div', {});
    let timer, asked = 0;
    async function reload() {
      const q = input.value.trim(), id = ++asked;
      if (idle && !q) return list.replaceChildren();
      let found;
      try { found = await api('GET', `${url}/users?q=${encodeURIComponent(q)}&group=${encodeURIComponent(inGroup)}`); }
      catch (e) { return toast(e.message, true); }
      if (id !== asked) return;
      // Гравця, який ще не заходив, uMod не знає, але за SteamID йому вже можна дати права.
      const items = !inGroup && isId(q) && !found.items.length ? [{ id: q, name: '', groups: [], permissions: [] }] : found.items;
      list.replaceChildren(...items.map(u => h('div', { class: 'item' }, h('div', {}, h('b', {}, userName(u)), u.name && h('div', { class: 'small dim' }, u.id)), action(u))),
        ...(!items.length ? [h('p', { class: 'dim' }, q ? inGroup ? tr('У групі такого гравця немає.') : tr('uMod не знає такого гравця. Введіть його SteamID, це 17 цифр.') : tr('Гравців ще немає.'))]
          : found.total > items.length ? [h('p', { class: 'small dim' }, tr`Показано ${items.length} з ${found.total}. Уточніть пошук.`)] : []));
    }
    input.oninput = () => { clearTimeout(timer); timer = setTimeout(reload, 250); };
    reload();
    return { node: h('div', { class: 'stack' }, input, list), reload };
  }

  function usersView() {
    if (user) return userView(user);
    return card(h('h3', {}, tr('Гравці')), h('p', { class: 'dim' }, tr('Зазвичай зручніше дати дозвіл групі. Окремому гравцю він потрібен рідко.')),
      userSearch(tr('Імʼя або SteamID гравця'), '', u => h('button', { type: 'button', class: 'link', onclick: () => { user = u; draw(); } }, tr('Права'))).node);
  }

  function userView(u) {
    const groups = h('div', { class: 'tags' }, h('div', { class: 'row' }, data.groups.map(g => {
      const box = h('input', { type: 'checkbox', checked: has(u.groups, g.name) });
      box.onchange = () => toggle(box, `${url}/member`, { group: g.name, user: u.id }, on => {
        u.groups = on ? [...u.groups, g.name] : u.groups.filter(x => !same(x, g.name));
        g.members += on ? 1 : -1;
        draw();
      });
      return h('label', {}, box, g.name);
    })));
    return h('div', { class: 'stack' },
      card(h('div', { class: 'row spread' }, h('div', {}, h('h3', {}, userName(u)), u.name && h('span', { class: 'small dim' }, u.id)),
        h('button', { type: 'button', onclick: () => { user = null; draw(); } }, tr('Інший гравець'))),
      h('b', {}, tr('Групи')), groups),
      permissionsCard(u, 'user', u.id, u.groups));
  }

  // ---- Дозволи ----

  /** Надсилає одну зміну. Якщо не вдалося, галочка повертається. */
  async function toggle(box, path, change, done) {
    const on = box.checked;
    box.disabled = true;
    try { await api('POST', path, { ...change, on }); done(on); }
    catch (e) { box.checked = !on; toast(e.message, true); }
    finally { box.disabled = false; }
  }

  /** target: група або гравець. from: групи, від яких він отримує дозволи. */
  function permissionsCard(target, kind, id, from) {
    const passed = inherited(data.groups, from), known = new Set(data.permissions.map(p => p.toLowerCase()));
    const search = h('input', { type: 'search', placeholder: tr('Знайти дозвіл або плагін'), 'aria-label': tr('Знайти дозвіл або плагін'), autocomplete: 'off', spellcheck: false });
    const empty = h('p', { class: 'dim', hidden: true }, tr('Нічого не знайдено.'));
    const sections = byPlugin(data.permissions, target.permissions, data.plugins).map(plugin => {
      const count = h('span', { class: 'small dim' });
      const recount = () => { count.textContent = tr`${plugin.permissions.filter(p => has(target.permissions, p)).length} з ${plugin.permissions.length}`; };
      const rows = plugin.permissions.map(p => {
        const own = has(target.permissions, p), via = passed.get(p.toLowerCase()), gone = !known.has(p.toLowerCase());
        // Дозвіл від батьківської групи uMod не дає видати ще раз, тому такий рядок лише показуємо.
        const locked = kind === 'group' && via && !own;
        const box = h('input', { type: 'checkbox', checked: own || locked, disabled: locked });
        box.onchange = () => toggle(box, `${url}/grant`, { [kind]: id, permission: p }, on => {
          target.permissions = on ? [...target.permissions, p] : target.permissions.filter(x => !same(x, p));
          recount();
          if (kind === 'group') summary();
        });
        return { text: p.toLowerCase(), node: h('label', { class: 'perm' }, box, h('code', {}, p),
          (via || gone) && h('span', { class: 'small dim' }, gone ? tr('плагін не завантажено') : tr`має від групи «${via}»`)) };
      });
      recount();
      return { title: plugin.title.toLowerCase(), rows, node: h('details', { open: plugin.permissions.some(p => has(target.permissions, p) || passed.has(p.toLowerCase())) }, h('summary', {}, h('b', {}, plugin.title), count), rows.map(r => r.node)) };
    });
    // Під час пошуку відкриті всі плагіни, у яких щось знайдено. Після нього повертається, як було.
    let before = null;
    search.oninput = () => {
      const q = search.value.trim().toLowerCase();
      before ??= sections.map(x => x.node.open);
      let any = false;
      sections.forEach((x, i) => {
        const whole = x.title.includes(q);
        let shown = 0;
        for (const r of x.rows) { const hit = whole || r.text.includes(q); r.node.hidden = !hit; shown += hit; }
        x.node.hidden = !shown;
        x.node.open = q ? shown > 0 : before[i];
        any ||= shown > 0;
      });
      if (!q) before = null;
      empty.hidden = any;
    };
    return card(h('h3', {}, tr('Дозволи')), search, h('div', { class: 'perms' }, sections.map(x => x.node)), empty);
  }

  /** Лічильники у списку груп змінюються без перемальовування дозволів. */
  function summary() {
    const g = data.groups.find(x => x.name === group);
    const line = body.querySelector('.perm-groups [aria-pressed=true] > :last-child');
    if (line) line.textContent = tr`Гравців: ${g.members}. Дозволів: ${g.permissions.length}.`;
  }
}
