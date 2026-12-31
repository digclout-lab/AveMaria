import { lang, tr, trServer } from './i18n.js';
import { act, api, card, h, isLive, openDialog, run, toast, ui } from './ui.js';
import { scheduleCard } from './schedule.js';

const size = bytes => bytes < 1024 * 1024 ? tr`${Math.max(1, Math.round(bytes / 1024))} КБ` : tr`${(bytes / 1048576).toLocaleString(lang, { maximumFractionDigits: 1 })} МБ`;
const switcher = (checked, onchange) => h('input', { type: 'checkbox', class: 'switch', role: 'switch', checked, onchange });
const seedInput = value => h('input', { type: 'number', min: 0, max: 2147483647, value: value ?? '' });
const sizeInput = value => h('input', { type: 'number', min: 1000, max: 6000, value: value ?? '', placeholder: tr('як зараз') });
const field = (label, input, hint) => h('label', { class: 'field' }, h('span', {}, label), input, hint && h('span', { class: 'small dim' }, hint));
const select = (value, options, onchange) => {
  const el = h('select', { onchange }, options.map(([v, label]) => h('option', { value: v }, label)));
  el.value = value;
  return el;
};
const number = input => input.value === '' ? null : Number(input.value);
const seedName = o => ({ value: `seed ${o.value}`, same: tr('та сама карта'), queue: tr('наступна карта з черги') })[o.seed] ?? tr('випадкова карта');

/** О котрій тут зазвичай оновлюють Rust: перший четвер місяця, 19:00 за Лондоном. */
function updateTime() {
  const day = new Date();
  day.setUTCDate(1);
  while (day.getUTCDay() !== 4) day.setUTCDate(day.getUTCDate() + 1);
  day.setUTCHours(19, 0, 0, 0);
  const london = Number(day.toLocaleString('en-GB', { timeZone: 'Europe/London', hour: '2-digit', hourCycle: 'h23' }));
  day.setUTCHours(19 - (london - 19));
  return day.toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' });
}

/** Поля вайпу, однакові для ручного вайпу й розкладу. data(): дані плагінів, які є на сервері. */
function wipeFields(s, value, data) {
  const own = !!s.settings.levelUrl;
  const what = select(value.blueprints ? 'all' : 'map', [['map', tr('Лише карту')], ['all', tr('Карту й креслення')]]);
  const seed = select(value.seed ?? 'random', [['random', tr('Випадкова')], ['value', tr('Свій seed')], ['queue', tr('Наступна з черги')], ['same', tr('Та сама')]], sync);
  const number1 = seedInput(value.value);
  const size1 = sizeInput(value.size);
  const seedField = field('Seed', number1);
  const backup = switcher(value.backup ?? true);
  const chosen = new Set(value.data ?? []);
  const clean = switcher(chosen.size > 0, sync);
  const list = h('div', { class: 'wipe-data' });

  function sync() {
    seedField.hidden = seed.value !== 'value';
    number1.required = !own && seed.value === 'value';
    list.hidden = !clean.checked;
  }
  function drawData() {
    const all = [...data()];
    for (const path of chosen) if (!all.some(d => d.path === path)) all.push({ path, files: 0, size: 0 }); // у розкладі є, а файлу зараз немає
    const row = d => h('label', { class: 'check' },
      h('input', { type: 'checkbox', checked: chosen.has(d.path), onchange: e => { chosen[e.target.checked ? 'add' : 'delete'](d.path); } }),
      h('span', {}, d.path, ' ', h('span', { class: 'small dim' }, !d.files ? tr('зараз немає') : d.files > 1 ? `${tr`файлів ${d.files}`}, ${size(d.size)}` : size(d.size))));
    const progress = all.filter(d => !d.setup), setup = all.filter(d => d.setup);
    list.replaceChildren(...[
      !all.length && h('p', { class: 'dim' }, tr('Плагіни й моди ще не зберегли жодних даних.')),
      ...progress.map(row),
      setup.length > 0 && h('p', { class: 'small dim' }, tr('Нижче не прогрес гравців, а те, що налаштували ви: набори, товари, бази. Зазвичай їх лишають.')),
      ...setup.map(row),
    ].filter(Boolean));
  }
  drawData();
  sync();
  return {
    nodes: [
      h('div', { class: 'fields' }, field(tr('Що стерти'), what), !own && field(tr('Нова карта'), seed), !own && seedField, !own && field(tr('Розмір'), size1)),
      own && h('p', { class: 'dim' }, tr('На сервері власна карта за посиланням. Світ почнеться спочатку на ній самій.')),
      h('label', { class: 'check' }, backup, tr('Спершу зробити копію')),
      h('label', { class: 'check' }, clean, tr('Очистити дані плагінів і модів')),
      list,
    ],
    drawData,
    pick(newSeed, newSize) {
      seed.value = 'value';
      number1.value = newSeed;
      size1.value = newSize ?? '';
      sync();
    },
    read: () => ({
      blueprints: what.value === 'all', seed: own ? 'same' : seed.value, value: seed.value === 'value' ? number(number1) : null, size: number(size1),
      backup: backup.checked, data: clean.checked ? [...chosen] : [],
    }),
  };
}

/** Вайп: ручний, черга карт і розклад. */
export function wipeSection(s) {
  const url = `/servers/${s.id}/wipe`;
  const now = () => ui.server() ?? s;
  let status = { map: [], blueprints: [], data: [], queue: [] };

  // ---- Ручний вайп ----
  const fields = wipeFields(s, {}, () => status.data);
  const warn = select('0', [['0', tr('Не попереджати')], ['1', tr('За 1 хвилину')], ['5', tr('За 5 хвилин')], ['15', tr('За 15 хвилин')]]);
  const start = h('button', { class: 'danger' }, tr('Почати вайп'));
  const progress = h('div', { role: 'status' });
  const form = h('form', { class: 'stack', onsubmit: e => { e.preventDefault(); confirmWipe(fields.read()); } },
    fields.nodes, h('div', { class: 'fields' }, field(tr('Попередити гравців'), warn, tr('Якщо сервер працює'))), h('div', {}, start));

  function confirmWipe(o) {
    const files = [...status.map, ...(o.blueprints ? status.blueprints : [])];
    const name = h('input', { autocomplete: 'off' });
    const ok = h('button', { class: 'danger', disabled: true }, tr('Почати вайп'));
    const title = now().settings.name;
    name.oninput = () => { ok.disabled = name.value !== title; };
    const d = openDialog(h('form', {
      class: 'stack',
      async onsubmit(e) {
        e.preventDefault();
        const body = { name: name.value, options: o, warnMinutes: Number(warn.value), message: tr('Вайп через {0} хв.') };
        if (await run(ok, () => api('POST', url, body))) { d.close(); load(); }
      },
    }, h('h3', {}, o.blueprints ? tr('Стерти карту й креслення?') : tr('Стерти карту?')),
    h('div', {}, h('b', {}, tr('Зникне')), h('ul', { class: 'wipe-list' },
      h('li', {}, tr('увесь світ: будівлі, речі, транспорт, команди гравців')),
      o.blueprints && h('li', {}, tr('креслення, які вивчили гравці')),
      o.data.map(p => h('li', {}, p))),
    h('p', { class: 'small dim' }, `${tr`Файлів гри: ${files.length}`}, ${size(files.reduce((sum, f) => sum + f.size, 0))}`)),
    h('div', {}, h('b', {}, tr('Залишиться')), h('ul', { class: 'wipe-list' },
      !o.blueprints && h('li', {}, tr('креслення гравців')),
      h('li', {}, tr('налаштування, адміністратори й бани')),
      h('li', {}, tr('плагіни, моди та клани гри')),
      h('li', {}, tr('підключення Rust+')))),
    !s.settings.levelUrl && h('p', {}, tr`Нова карта: ${seedName(o)}`, o.size ? `, ${tr`розмір ${o.size}`}` : ''),
    o.backup ? h('p', { class: 'dim' }, tr('Спершу буде копія. Якщо вона не вдасться, панель нічого не зітре.'))
      : h('p', { class: 'notice bad' }, tr('Копії не буде. Повернути старий світ не вдасться.')),
    isLive(now()) && h('p', { class: 'dim' }, tr('Сервер зупиниться і після вайпу запуститься сам.')),
    h('label', { class: 'field' }, h('span', {}, tr('Введіть назву сервера')), name),
    h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  // ---- Черга карт ----
  const queue = h('div', {});
  const queueSeed = seedInput(), queueSize = sizeInput();
  queueSeed.required = true;
  const add = h('button', {}, tr('Додати в чергу'));
  const saveQueue = async items => { status.queue = await api('PUT', `${url}/queue`, items); drawQueue(); };
  function drawQueue() {
    queue.replaceChildren(...(status.queue.length ? status.queue.map((q, i) => h('div', { class: 'item' },
      h('div', {}, h('b', {}, `Seed ${q.seed}`), h('div', { class: 'small dim' }, [q.size && tr`розмір ${q.size}`, i === 0 && tr('наступна')].filter(Boolean).join(', '))),
      h('div', { class: 'row' }, act(tr('Видалити'), 'link danger', () => saveQueue(status.queue.filter((_, j) => j !== i))))))
      : [h('p', { class: 'dim' }, tr('Черга порожня, тому карта буде випадкова.'))]));
  }
  const queueForm = h('form', {
    class: 'wipe-queue',
    async onsubmit(e) {
      e.preventDefault();
      if (await run(add, () => saveQueue([...status.queue, { seed: number(queueSeed), size: number(queueSize) }]))) queueSeed.value = '';
    },
  }, field('Seed', queueSeed), field(tr('Розмір'), queueSize), add);

  // ---- Стан ----
  const root = h('div', { class: 'stack' });
  let timer = 0;
  async function load() {
    clearTimeout(timer);
    const before = status.stage;
    try { status = await api('GET', url); }
    catch (e) { if (!before) return toast(e.message, true); }
    if (before && !status.stage && !status.error) toast(tr('Вайп завершено'));
    form.hidden = !!status.stage;
    progress.replaceChildren(...[
      status.stage && h('div', { class: 'row spread notice' },
        h('span', {}, trServer(status.stage), status.until && `. ${tr`Вайп о ${new Date(status.until).toLocaleTimeString(lang, { hour: '2-digit', minute: '2-digit' })}`}`),
        status.until && act(tr('Скасувати вайп'), '', () => api('POST', `${url}/cancel`).then(load))),
      status.error && h('p', { class: 'notice bad' }, trServer(status.error)),
    ].filter(Boolean));
    if (!status.stage) fields.drawData();
    drawQueue();
    if (status.stage) timer = setTimeout(() => { if (root.isConnected) load(); }, 1500);
  }
  load();

  // ---- Seed із перегляду карти ----
  // window.dispatchEvent(new CustomEvent('pick-seed', { detail: { serverId, seed, size } })) або той самий обʼєкт у localStorage['pick-seed'].
  function pick(detail) {
    if (detail?.serverId !== s.id || !Number.isInteger(detail.seed)) return false;
    localStorage.removeItem('pick-seed');
    fields.pick(detail.seed, detail.size);
    queueSeed.value = detail.seed;
    queueSize.value = detail.size ?? '';
    return true;
  }
  window.addEventListener('pick-seed', function onPick(e) {
    if (!root.isConnected) return window.removeEventListener('pick-seed', onPick);
    if (!pick(e.detail)) return;
    toast(tr('Seed підставлено у вайп'));
    root.scrollIntoView({ block: 'start' });
  });
  try { pick(JSON.parse(localStorage.getItem('pick-seed'))); } catch { localStorage.removeItem('pick-seed'); }

  // ---- Розклад ----
  function scheduleOptions(value) {
    const own = wipeFields(s, value, () => status.data);
    const first = switcher(!!value.firstThursday, sync);
    const node = h('div', { class: 'stack' },
      h('label', { class: 'check' }, first, h('span', {}, tr('Лише в перший четвер місяця'),
        h('span', { class: 'small dim wipe-hint' }, tr`У цей день оновлюють Rust, зазвичай о ${updateTime()} за вашим часом. Гра без оновлення не пустить гравців, тож оновіть і сервер.`))),
      own.nodes);
    // Дні вибирають у спільному вікні розкладу. Для першого четверга вибір днів зайвий.
    function sync() {
      const days = node.closest('form')?.querySelector('.days');
      if (!days) return;
      days.hidden = first.checked;
      if (first.checked) for (const d of days.querySelectorAll('input')) d.checked = d.value === '4';
    }
    queueMicrotask(sync);
    return { node, read: () => ({ ...own.read(), firstThursday: first.checked }) };
  }

  root.append(
    card(h('h3', {}, tr('Вайп')), h('p', { class: 'dim' }, tr('Починає світ спочатку на новій карті. Якщо сервер працює, панель зупинить його, а потім запустить знову.')), progress, form),
    ...(s.settings.levelUrl ? [] : [card(h('h3', {}, tr('Черга карт')), h('p', { class: 'dim' }, tr('Підберіть карти наперед. Кожен вайп із варіантом «Наступна з черги» візьме першу з них.')), queue, queueForm)]),
    scheduleCard(s, 'wipe', {
      title: tr('Вайп за розкладом'),
      hint: tr('Гравці отримають попередження за 15, 5 і 1 хвилину.'),
      warn: tr('Вайп через {0} хв.'),
      options: scheduleOptions,
      describe: o => [o.firstThursday && tr('лише перший четвер місяця'), o.blueprints ? tr('карта й креслення') : tr('лише карта'), !s.settings.levelUrl && seedName(o),
        o.backup === false ? tr('без копії') : tr('з копією'), o.data?.length && tr('з даними плагінів')].filter(Boolean).join(', '),
    }));
  return root;
}
