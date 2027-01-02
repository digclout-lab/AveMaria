import { tr } from './i18n.js';
import { act, api, card, h, openDialog, run, toast, ui } from './ui.js';

const COUNTS = 'MonumentCounts', PROCEDURAL = 'Procedural Map';
const TIERS = ['PercentageTier0', 'PercentageTier1', 'PercentageTier2'];
const BIOMES = ['PercentageBiomeArid', 'PercentageBiomeTemperate', 'PercentageBiomeTundra', 'PercentageBiomeArctic'];

/** Те, з чим гра створює звичайну карту. */
const NORMAL = {
  PercentageTier0: .3, PercentageTier1: .3, PercentageTier2: .4,
  PercentageBiomeArid: .4, PercentageBiomeTemperate: .15, PercentageBiomeTundra: .15, PercentageBiomeArctic: .3,
  MainRoads: true, SideRoads: true, Trails: true, Rivers: true, Powerlines: true, AboveGroundRails: true, BelowGroundRails: true, UnderwaterLabs: true,
  PrefabBlacklist: [],
};

/**
 * Памʼятки. path: частина шляху файлу гри, однакова для всіх різновидів. Гра шукає її в чорному списку,
 * мод MapRules у списку кількостей. usual: скільки гра ставить щонайбільше, min: з якого розміру карти.
 */
const item = (path, name, usual = 1, { min = 0, max = 10, big, safe } = {}) => ({ path, name, usual: size => typeof usual === 'function' ? usual(size) : usual, min, max, big, safe });
export const groups = () => [
  [tr('Великі'), [
    item('monument/xlarge/launch_site_1', tr('Космодром'), 1, { min: 3500, big: true }),
    item('monument/large/excavator_1', tr('Гігантський екскаватор'), 1, { min: 3500, big: true }),
    item('monument/large/airfield_1', tr('Аеродром'), 1, { big: true }),
    item('monument/large/military_tunnel_1', tr('Військові тунелі'), 1, { big: true }),
    item('monument/large/powerplant_1', tr('Електростанція'), 1, { big: true }),
    item('monument/large/trainyard_1', tr('Залізничне депо'), 1, { big: true }),
    item('monument/large/water_treatment_plant_1', tr('Водоочисна станція'), 1, { big: true }),
    item('monument/medium/nuclear_missile_silo', tr('Ракетна шахта'), 1, { big: true }),
    item('monument/arctic_bases/arctic_research_base_a', tr('Арктична дослідницька база'), 1, { big: true }),
    item('monument/military_bases/desert_military_base_', tr('Військова база в пустелі'), 1, { big: true }),
  ]],
  [tr('Середні'), [
    item('monument/medium/compound', tr('Аванпост'), 1, { safe: true }),
    item('monument/medium/bandit_town', tr('Табір бандитів'), 1, { safe: true }),
    item('monument/medium/apartments_complex_1', tr('Житловий комплекс')),
    item('monument/medium/junkyard_1', tr('Звалище')),
    item('monument/medium/radtown_small_3', tr('Каналізація')),
    item('monument/roadside/radtown_1', tr('Радтаун')),
    item('monument/small/satellite_dish', tr('Супутникові антени')),
    item('monument/small/sphere_tank', tr('Купол')),
  ]],
  [tr('Малі'), [
    item('monument/roadside/gas_station_1', tr('Заправка'), 3, { max: 20 }),
    item('monument/roadside/supermarket_1', tr('Супермаркет'), 3, { max: 20 }),
    item('monument/roadside/warehouse', tr('Гірничий склад'), 3, { max: 20 }),
    item('monument/small/stables_a', tr('Ранчо'), 1, { safe: true }),
    item('monument/small/stables_b', tr('Велика стайня'), 1, { safe: true }),
    item('monument/small/mining_quarry_a', tr('Сірчаний карʼєр')),
    item('monument/small/mining_quarry_b', tr('Камʼяний карʼєр')),
    item('monument/small/mining_quarry_c', tr('Карʼєр якісного металу')),
  ]],
  [tr('Прибережні та морські'), [
    item('monument/harbor/harbor_', tr('Гавань'), 2),
    item('monument/harbor/ferry_terminal_1', tr('Поромний термінал')),
    item('monument/fishing_village/', tr('Рибальське селище'), 3, { safe: true }),
    item('monument/lighthouse/', tr('Маяк'), 2),
    item('monument/offshore/oilrig_2', tr('Нафтова вишка'), 1, { max: 4 }),
    item('monument/offshore/oilrig_1', tr('Велика нафтова вишка'), 1, { max: 4 }),
    item('monument/underwater_lab/', tr('Підводна лабораторія'), 1, { max: 5 }),
  ]],
  [tr('Підземні'), [
    item('monument/cave/', tr('Печера'), 10, { max: 30 }),
    item('tunnel-entrance/', tr('Вхід у метро'), 8, { max: 20 }),
  ]],
  [tr('Дрібні та природні'), [
    item('monument/tiny/water_well_', tr('Колодязь'), 12, { max: 30 }),
    item('monument/swamp/', tr('Болото'), 3, { max: 20, safe: true }),
    item('monument/ice_lakes/', tr('Замерзле озеро'), 3, { max: 20, safe: true }),
    item('monument/jungle_ruins/jungle_ruins_', tr('Руїни в джунглях'), 5, { max: 20, safe: true }),
    item('monument/jungle_ruins/jungle_ziggurat_a', tr('Зикурат у джунглях')),
    item('unique_environment/jungle/', tr('Болото в джунглях'), size => size < 4500 ? 2 : 3, { safe: true }),
    item('unique_environment/lake/', tr('Озеро'), size => size < 4500 ? 1 : 2, { min: 4000, safe: true }),
    item('unique_environment/oasis/', tr('Оазис'), size => size < 4500 ? 1 : 2, { min: 4000, safe: true }),
    item('unique_environment/canyon/', tr('Каньйон'), size => size < 5000 ? 1 : 2, { min: 4500, safe: true }),
    item('autospawn/mountain/', tr('Гора'), 1, { min: 5000, max: 5, safe: true }),
  ]],
];
const all = () => groups().flatMap(([, items]) => items);

const switches = () => [
  ['MainRoads', tr('Головна дорога'), tr('Кільце навколо острова, лише на карті від 4000')],
  ['SideRoads', tr('Дороги до памʼяток')],
  ['Trails', tr('Ґрунтові стежки')],
  ['Rivers', tr('Річки')],
  ['Powerlines', tr('Лінії електропередач')],
  ['AboveGroundRails', tr('Залізниця'), tr('Лише на великій карті: кільце колії зʼявляється від 4250')],
  ['BelowGroundRails', tr('Метро'), tr('Тунелі з поїздами. Входи зникнуть теж')],
];

const without = test => ({ PrefabBlacklist: all().filter(test).map(i => i.path) });
const presets = () => [
  [tr('Звичайна'), {}],
  [tr('Багато великих РТ'), { [COUNTS]: Object.fromEntries(all().filter(i => i.big).map(i => [i.path, 2])) }],
  [tr('Багато дрібних РТ'), { [COUNTS]: { 'monument/roadside/gas_station_1': 7, 'monument/roadside/supermarket_1': 7, 'monument/roadside/warehouse': 7, 'monument/harbor/harbor_': 4, 'monument/lighthouse/': 4 } }],
  [tr('Мирна, без РТ'), { ...without(i => !i.safe), UnderwaterLabs: false }],
  [tr('Лише головна дорога'), { ...without(() => true), UnderwaterLabs: false, Powerlines: false, AboveGroundRails: false, BelowGroundRails: false }],
];

const MAX_DESERT = 90;

/** Цілі відсотки з часток, разом рівно 100. */
export function percents(shares) {
  const sum = shares.reduce((a, b) => a + b, 0);
  const exact = shares.map(v => sum > 0 ? v / sum * 100 : 100 / shares.length);
  const whole = exact.map(Math.floor);
  const order = exact.map((v, i) => [v - whole[i], i]).sort((a, b) => b[0] - a[0] || a[1] - b[1]);
  for (let left = 100 - whole.reduce((a, b) => a + b, 0), n = 0; n < left; n++) whole[order[n][1]]++;
  return whole;
}

/** Один повзунок пересунули: решта ділить залишок так, як ділила його досі. */
export function rebalance(values, index, value) {
  const others = values.filter((_, i) => i !== index);
  const shares = percents(others.some(v => v > 0) ? others : others.map(() => 1));
  const left = 100 - value, exact = shares.map(v => v * left / 100), whole = exact.map(Math.floor);
  const order = exact.map((v, i) => [v - whole[i], i]).sort((a, b) => b[0] - a[0] || a[1] - b[1]);
  for (let rest = left - whole.reduce((a, b) => a + b, 0), n = 0; n < rest; n++) whole[order[n][1]]++;
  return values.map((_, i) => i === index ? value : whole.shift());
}

/** Скільки цих памʼяток просить config на карті такого розміру. 0: заборонено. */
export function countOf(config, i, size) {
  if (config.PrefabBlacklist?.includes(i.path) || (i.path === 'monument/underwater_lab/' && config.UnderwaterLabs === false)
    || (i.path === 'tunnel-entrance/' && config.BelowGroundRails === false)) return 0;
  return config[COUNTS]?.[i.path] ?? i.usual(size);
}

/** Змінює кількість. Звичайну не записуємо: тоді гра вирішує сама і мод не потрібен. */
export function setCount(config, i, size, count) {
  const banned = (config.PrefabBlacklist ?? []).filter(p => p !== i.path), counts = { ...config[COUNTS] };
  delete counts[i.path];
  if (count === 0) banned.push(i.path);
  else if (count !== i.usual(size)) counts[i.path] = count;
  const next = { ...config, PrefabBlacklist: banned };
  if (Object.keys(counts).length) next[COUNTS] = counts; else delete next[COUNTS];
  if (i.path === 'monument/underwater_lab/') next.UnderwaterLabs = count > 0;
  if (i.path === 'tunnel-entrance/' && count > 0) next.BelowGroundRails = true;
  return next;
}

/** Метро вимикають разом із входами: гра сама їх не прибирає. */
export function setSwitch(config, key, on) {
  const next = { ...config, [key]: on };
  if (key === 'BelowGroundRails') next.PrefabBlacklist = [...(config.PrefabBlacklist ?? []).filter(p => p !== 'tunnel-entrance/'), ...on ? [] : ['tunnel-entrance/']];
  return next;
}

const isNormal = c => Object.keys(c).every(k => JSON.stringify(c[k]) === JSON.stringify(NORMAL[k]));

/** Конструктор карти. */
export function builderSection(s) {
  const size = s.settings.worldSize;
  const hint = h('p', { class: 'dim' }, tr('Що буде на новій карті: природа, дороги й памʼятки (РТ).'));
  if (s.settings.levelUrl || s.settings.level !== PROCEDURAL) {
    return card(h('h3', {}, tr('Конструктор карти')), h('p', { class: 'notice' }, s.settings.levelUrl
      ? tr('Сервер завантажує власну карту за посиланням, тому конструктор вимкнено. Щоб скористатися ним, приберіть посилання.')
      : tr('Конструктор працює лише з типом карти Procedural Map. Змінити тип можна в налаштуваннях сервера.')));
  }
  const url = `/servers/${s.id}/map-config`;
  const state = h('div', { class: 'stack' }), form = h('div', { class: 'stack' }), bar = h('div', { class: 'save-bar' }), templates = h('div', { class: 'row' });
  let saved = null, config = null, own = [];

  const load = view => {
    saved = view;
    config = { ...structuredClone(NORMAL), ...view.config };
    draw();
  };
  const dirty = () => JSON.stringify(config) !== JSON.stringify({ ...NORMAL, ...saved.config });
  const change = next => { config = next; drawState(); };
  /** Шаблон замінює все, крім полів файлу, яких ця сторінка не знає. */
  const apply = preset => {
    const known = [...Object.keys(NORMAL), COUNTS];
    const rest = Object.fromEntries(Object.entries(config).filter(([k]) => !known.includes(k)));
    const extra = (config.PrefabBlacklist ?? []).filter(p => !all().some(i => i.path === p));
    config = { ...rest, ...structuredClone(NORMAL), ...structuredClone(preset) };
    config.PrefabBlacklist = [...new Set([...config.PrefabBlacklist, ...extra])];
    draw();
  };

  function drawState() {
    const { mapCreated, applied, broken } = saved;
    state.replaceChildren(...[
      broken && h('p', { class: 'notice bad' }, tr('Файл налаштувань карти пошкоджено, гра його не прочитає. Після збереження панель створить новий, а старий лишить із закінченням .bad.')),
      mapCreated && !applied && h('p', { class: 'notice' }, tr('Карту вже створено з іншими налаштуваннями, і сама вона не зміниться. Збережені тут налаштування почнуть діяти після вайпу карти або з новим seed.')),
      mapCreated && applied && saved.config && h('p', { class: 'dim' }, tr('Поточну карту створено з цими налаштуваннями. Зміни почнуть діяти після вайпу карти або з новим seed.')),
      !mapCreated && h('p', { class: 'dim' }, tr('Карти ще немає: гра створить її з цими налаштуваннями під час запуску.')),
    ].filter(Boolean));
    const changed = dirty();
    const save = act(tr('Зберегти'), 'primary', async () => load(isNormal(config) ? await api('DELETE', url) : await api('PUT', url, config)), tr('Налаштування карти збережено'));
    save.disabled = !changed && !broken;
    bar.replaceChildren(h('span', { class: 'dim' }, changed ? tr('Є незбережені зміни') : saved.config ? tr('Змінену карту збережено') : tr('Зараз звичайна карта')),
      h('div', { class: 'row' },
        h('button', { type: 'button', onclick: () => window.dispatchEvent(new CustomEvent('preview-map', { detail: { serverId: s.id, config: isNormal(config) ? {} : structuredClone(config) } })) }, tr('Показати карту з цими налаштуваннями')),
        (saved.config || broken) && h('button', { type: 'button', onclick: reset }, tr('Повернути звичайну карту')), save));
  }

  function reset() {
    const d = openDialog(h('h3', {}, tr('Повернути звичайну карту?')),
      h('p', {}, tr('Панель видалить налаштування конструктора для цього сервера. Збережені шаблони й поточна карта лишаться.')),
      h('div', { class: 'row' }, act(tr('Повернути'), 'danger', async () => { load(await api('DELETE', url)); d.close(); }, tr('Нова карта буде звичайною')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати'))));
    d.classList.add('stack');
  }

  /** Повзунки, що разом завжди дають 100%. */
  function shares(title, note, keys, names, extra) {
    let values = percents(keys.map(k => config[k] ?? 0));
    const rows = keys.map((k, i) => slider(names[i], values[i], v => {
      values = rebalance(values, i, v);
      // На 100% пустелі гра робить карту без пустелі взагалі, а на 90% вона ще працює.
      if (keys === BIOMES && values[0] > MAX_DESERT) values = rebalance(values, 0, MAX_DESERT);
      rows.forEach((r, j) => r.show(values[j]));
      change({ ...config, ...Object.fromEntries(keys.map((key, j) => [key, values[j] / 100])) });
    }));
    return h('div', { class: 'mb-shares' }, h('h4', {}, title), h('p', { class: 'small dim' }, note), rows.map(r => r.node), extra);
  }

  function slider(name, value, oninput) {
    const input = h('input', { type: 'range', min: 0, max: 100, step: 1 }), text = h('output', {});
    const show = v => { input.value = String(v); text.textContent = `${v}%`; };
    input.addEventListener('input', () => { show(Number(input.value)); oninput(Number(input.value)); });
    show(value);
    return { show, node: h('label', { class: 'mb-slider' }, h('span', {}, name), input, text) };
  }

  function monument(i) {
    const small = size < i.min, count = countOf(config, i, size);
    const number = h('input', { type: 'number', min: 1, max: i.max, value: String(count || i.usual(size)), disabled: !count, 'aria-label': tr`${i.name}: кількість` });
    const box = h('input', { type: 'checkbox', checked: count > 0 });
    const set = n => change(setCount(config, i, size, n));
    box.addEventListener('change', () => {
      number.disabled = !box.checked;
      set(box.checked ? Number(number.value) : 0);
      if (i.path === 'tunnel-entrance/') draw();
    });
    number.addEventListener('change', () => {
      const n = Math.min(i.max, Math.max(1, Math.round(Number(number.value)) || i.usual(size)));
      number.value = String(n);
      set(n);
    });
    return h('div', { class: small ? 'mb-item off' : 'mb-item' },
      h('label', { class: 'check' }, box, h('span', {}, i.name,
        small && h('span', { class: 'small dim' }, tr`Лише на карті від ${i.min}`))), number);
  }

  function draw() {
    const opened = [...form.querySelectorAll('details')].map(d => d.open);
    form.replaceChildren(
      h('div', { class: 'split mb-top' },
        shares(tr('Природа'), tr('Разом завжди 100%: коли змінюєте одне, решта підлаштовується. На суші виходить приблизно, а пустелі помітно менше, ніж вказано.'), BIOMES,
          [tr('Пустеля'), tr('Ліс і луки'), tr('Тундра'), tr('Сніг')],
          h('p', { class: 'small dim' }, tr('Джунглі гра додає сама між лісом і пустелею. Змінити їхню частку вона не дає.'))),
        shares(tr('Зони'), tr('Від зони залежить, які памʼятки в ній стоять і скільки там здобичі. Найкраща здобич у небезпечній.'), TIERS,
          [tr('Спокійна'), tr('Середня'), tr('Небезпечна')],
          h('div', { class: 'mb-switches' }, h('h4', {}, tr('Дороги й річки')), switches().map(([key, name, note]) => h('label', { class: 'check' },
            h('input', { type: 'checkbox', class: 'switch', role: 'switch', checked: config[key] !== false, onchange: e => { change(setSwitch(config, key, e.target.checked)); if (key === 'BelowGroundRails') draw(); } }),
            h('span', {}, name, note && h('span', { class: 'small dim' }, note))))))),
      h('div', { class: 'stack mb-monuments' }, h('h4', {}, tr('Памʼятки (РТ)')),
        h('p', { class: 'small dim' }, tr('Зніміть позначку, і такої памʼятки не буде. Число показує, скільки їх поставити щонайбільше: якщо на карті забракне місця, гра поставить менше, а додаткові великі памʼятки можуть витіснити інші. Більше місця дає більша карта. Для своєї кількості панель сама додасть на сервер Harmony-мод MapRules.')),
        config.PrefabWhitelist?.length > 0 && h('p', { class: 'notice' }, tr('У файлі карти є список PrefabWhitelist. З ним гра ставить лише те, що в ньому названо, навіть каміння й скелі.')),
        groups().map(([name, items], n) => h('details', { open: opened.length ? opened[n] : n === 0 }, h('summary', {}, h('b', {}, name),
          h('span', { class: 'small dim' }, items.map(i => i.name).join(', '))), h('div', { class: 'mb-grid' }, items.map(monument))))));
    drawState();
  }

  function drawTemplates() {
    templates.replaceChildren(
      ...presets().map(([name, value]) => h('button', { type: 'button', onclick: () => { apply(value); toast(tr`Застосовано: ${name}. Не забудьте зберегти.`); } }, name)),
      ...own.map(t => h('span', { class: 'mb-own' },
        h('button', { type: 'button', onclick: () => { apply(t.config); toast(tr`Застосовано: ${t.name}. Не забудьте зберегти.`); } }, t.name),
        h('button', { type: 'button', class: 'link danger', 'aria-label': tr`Видалити шаблон ${t.name}`, onclick: () => remove(t) }, '×'))),
      h('button', { type: 'button', class: 'link', onclick: add }, tr('Зберегти як шаблон')));
  }

  function remove(t) {
    const d = openDialog(h('h3', {}, tr`Видалити шаблон ${t.name}?`), h('p', {}, tr('Він зникне для всіх серверів. Карти, які вже його використали, не зміняться.')),
      h('div', { class: 'row' }, act(tr('Видалити'), 'danger', async () => { own = await api('DELETE', `/map-templates/${t.id}`); drawTemplates(); d.close(); }),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати'))));
    d.classList.add('stack');
  }

  function add() {
    const name = h('input', { type: 'text', required: true, maxLength: 60 }), ok = h('button', { class: 'primary' }, tr('Зберегти'));
    const d = openDialog(h('form', { class: 'stack', async onsubmit(e) {
      e.preventDefault();
      if (await run(ok, async () => { own = await api('POST', '/map-templates', { name: name.value, config }); drawTemplates(); }, tr('Шаблон збережено'))) d.close();
    } }, h('h3', {}, tr('Зберегти як шаблон')), h('label', { class: 'field' }, h('span', {}, tr('Назва')), name,
      h('span', { class: 'small dim' }, tr('Шаблон буде на всіх серверах. Шаблон із такою самою назвою заміниться.'))),
    h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  (async () => {
    try {
      const [view, list] = await Promise.all([api('GET', url), api('GET', '/map-templates')]);
      own = list;
      drawTemplates();
      load(view);
    } catch (e) { state.replaceChildren(h('p', { class: 'notice bad' }, e.message)); }
  })();
  return card(h('h3', {}, tr('Конструктор карти')), hint, state, templates, form, bar);
}
