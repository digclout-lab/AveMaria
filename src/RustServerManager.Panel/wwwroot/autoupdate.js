import { lang, tr } from './i18n.js';
import { scheduleCard } from './schedule.js';
import { act, api, card, h, openDialog, run, ui } from './ui.js';

const HOUR = 3600000;
const date = value => new Date(value).toLocaleString(lang, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const select = (value, choices) => h('select', {}, choices.map(([v, label]) => h('option', { value: String(v), selected: v === value }, label)));
const field = (label, input, hint) => h('label', { class: 'field' }, h('span', {}, label), input, hint && h('span', { class: 'small dim' }, hint));
const check = (label, checked) => {
  const input = h('input', { type: 'checkbox', class: 'switch', role: 'switch', checked });
  return { input, node: h('label', { class: 'check' }, input, label) };
};
const message = () => tr('Вийшло оновлення. Сервер перезапуститься через {0} хв.');
const minutes = () => [[0, tr('Не попереджати, оновити одразу')], [5, tr('За 5 хвилин')], [15, tr('За 15 хвилин')], [30, tr('За 30 хвилин')]];

/** Поля, спільні для кнопки «Оновити» і для розкладу. */
function common(value, live = true) {
  const warn = select(value.minutes ?? 15, minutes());
  const text = h('input', { type: 'text', maxLength: 200, value: value.message || message() });
  const textField = field(tr('Повідомлення в чаті'), text, tr('Замість {0} панель підставить, скільки хвилин лишилося.'));
  const sync = () => { textField.hidden = warn.value === '0'; };
  warn.onchange = sync; sync();
  const backup = check(tr('Зробити копію перед оновленням'), value.backup ?? true);
  return {
    nodes: [live && field(tr('Попередити гравців'), warn), live && textField, backup.node],
    read: () => ({ minutes: live ? Number(warn.value) : 0, message: text.value.trim(), backup: backup.input.checked }),
  };
}

function scheduleOptions(value, hasOxide) {
  const base = common(value);
  const oxide = check(tr('Оновлювати uMod, навіть якщо нової версії Rust немає'), value.oxide ?? true);
  const wait = select(value.waitHours ?? 24, [[0, tr('Не чекати')], [24, tr('До 1 доби')], [72, tr('До 3 діб')], [168, tr('До 7 діб')]]);
  return {
    node: h('div', { class: 'stack' }, base.nodes, hasOxide && oxide.node,
      hasOxide && field(tr('Чекати на новий uMod після виходу Rust'), wait, tr('uMod не повідомляє, для якої версії Rust його зроблено. Панель порівнює дати виходу. Коли цей час мине, Rust оновиться, навіть якщо нового uMod немає.'))),
    read: () => ({ ...base.read(), oxide: oxide.input.checked, waitHours: Number(wait.value) }),
  };
}

const describe = o => [
  (o.minutes ?? 15) ? tr`Попередження за ${o.minutes ?? 15} хв` : tr('Без попередження'),
  (o.backup ?? true) ? tr('з копією') : tr('без копії'),
].join(', ');

/** Оновлення Rust і uMod: версії, кнопка «Оновити», розклад. */
export function autoUpdateSection(s) {
  const url = `/servers/${s.id}/autoupdate`;
  const versions = h('div', {}), status = h('div', { 'aria-live': 'polite' }), checked = h('span', { class: 'small dim' });
  const update = h('button', { type: 'button', class: 'primary', disabled: true, onclick: ask }, tr('Оновити…'));
  const recheck = act(tr('Перевірити'), '', async () => {
    checked.textContent = tr('Питаємо у Steam. Це може тривати до хвилини.');
    try { show(await api('POST', `${url}/check`)); }
    catch (e) { await load(); throw e; }
  });
  const box = card(h('h3', {}, tr('Оновлення Rust і uMod')), versions, status, h('div', { class: 'row' }, update, recheck, checked));

  function row(name, v, build) {
    const label = x => build ? tr`збірка ${x}` : x;
    return h('div', { class: 'item' },
      h('div', {}, h('b', {}, name),
        h('div', { class: 'small dim' }, v.installed ? tr`Встановлено: ${label(v.installed)}` : tr('Встановлена версія невідома')),
        v.latest && h('div', { class: 'small dim' }, tr`Доступно: ${label(v.latest)} від ${date(v.released)}`)),
      v.latest && h('span', { class: v.fresh ? 'badge warn upd-badge' : 'badge ok upd-badge' }, v.fresh ? tr('Є оновлення') : tr('Остання версія')));
  }

  let shown = '';
  function show(v) {
    checked.textContent = v.checkedAt ? tr`Перевірено ${date(v.checkedAt)}` : tr('Ще не перевірено');
    update.disabled = v.updating || !(v.rust.fresh || v.oxide?.fresh);
    recheck.hidden = v.updating;
    const left = v.startsAt && Math.max(0, Math.ceil((new Date(v.startsAt) - Date.now()) / 60000));
    // Сторінка опитує панель щодві секунди. Без змін не перемальовуємо, щоб не губити фокус кнопки.
    const key = JSON.stringify([v, left]);
    if (key === shown) return;
    shown = key;
    versions.replaceChildren(row('Rust', v.rust, true), ...(v.oxide ? [row('uMod', v.oxide, false)] : []));
    if (v.oxide && v.checkedAt && !v.oxide.latest) versions.append(h('p', { class: 'notice' }, tr('Не вдалося дізнатися останню версію uMod.')));
    status.hidden = !v.updating;
    status.replaceChildren(...(!v.updating ? [] : v.startsAt
      ? [h('div', { class: 'notice row spread' }, h('span', {}, tr`Оновлення почнеться приблизно через ${left} хв.`),
        act(tr('Скасувати оновлення'), '', async () => { await api('POST', `${url}/cancel`, { message: tr('Оновлення скасовано, сервер працює далі.') }); }, tr('Оновлення скасовано')))]
      : [h('p', { class: 'notice' }, tr('Сервер оновлюється. Хід видно в консолі.'))]));
  }

  async function load() { const v = await api('GET', url); show(v); return v; }

  function ask() {
    const base = common({}, ui.server()?.state === 'running');
    const ok = h('button', { class: 'primary' }, tr('Оновити'));
    const d = openDialog(h('form', {
      class: 'stack',
      async onsubmit(e) {
        e.preventDefault();
        if (await run(ok, async () => { await api('POST', `${url}/run`, base.read()); await load(); }, tr('Оновлення заплановано'))) d.close();
      },
    },
    h('h3', {}, tr('Оновити сервер')),
    h('p', { class: 'dim' }, tr('Панель зупинить сервер, встановить нову версію і знову запустить його, якщо він працював. Плагіни залишаться. Світ теж, але після великого щомісячного оновлення Rust гра може почати його заново.')),
    base.nodes,
    h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  // Власний таймер: ui.onTick один на вкладку, а частин на ній кілька.
  const timer = setInterval(() => {
    if (!box.isConnected) return clearInterval(timer);
    if (!document.hidden && !recheck.disabled) load().catch(() => { /* про звʼязок із панеллю скаже загальне оновлення */ });
  }, 2000);
  load().then(v => {
    if (s.state !== 'notInstalled' && !v.updating && (!v.checkedAt || Date.now() - new Date(v.checkedAt) > HOUR)) recheck.click();
  }).catch(() => {});

  return h('div', { class: 'stack' }, box, scheduleCard(s, 'update', {
    title: tr('Оновлення за розкладом'),
    hint: tr('У вибраний час панель перевірить нову версію. Якщо її немає, сервер працює далі, а гравці нічого не побачать. Якщо є, панель попередить гравців і оновить сервер.'),
    options: value => scheduleOptions(value, !!s.oxideVersion),
    describe,
  }));
}
