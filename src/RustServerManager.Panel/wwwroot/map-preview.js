import { tr, trServer } from './i18n.js';
import { act, api, card, gb, h, openDialog, run, toast, ui } from './ui.js';

const MAX_SEED = 2147483647;
const TILES = 6;
const MARGIN = 500; // стільки пікселів моря гра малює навколо карти

/** Групи памʼяток для фільтра. Перша, що підійшла. */
const GROUPS = [
  { id: 'tunnel', label: () => tr('Входи в метро'), test: m => m.prefab.includes('/tunnel-entrance/') },
  { id: 'power', label: () => tr('Підстанції'), test: m => m.prefab.includes('/power substations/') },
  { id: 'cave', label: () => tr('Печери'), test: m => m.type === 'Cave' },
  { id: 'nature', label: () => tr('Озера, болота, колодязі, руїни'), test: m => ['Lake', 'Oasis', 'WaterWell'].includes(m.type) || /\/(swamp|jungle_ruins)\//.test(m.prefab) },
  { id: 'small', label: () => tr('Малі памʼятки'), test: m => /\/(roadside|small|fishing_village|lighthouse)\//.test(m.prefab) && !/sphere_tank|satellite_dish/.test(m.prefab) },
  { id: 'main', label: () => tr('Великі памʼятки'), test: () => true },
];
const ORDER = ['main', 'small', 'tunnel', 'cave', 'nature', 'power'];
export const groupOf = m => GROUPS.find(g => g.test(m)).id;

/** Місце точки на картинці, частка від 0 до 1. Північ угорі. */
export function place(map, m) {
  const land = map.pixels - 2 * MARGIN;
  return { x: (MARGIN + (m.x / map.size + 0.5) * land) / map.pixels, y: (MARGIN + (0.5 - m.z / map.size) * land) / map.pixels };
}

/** Яку частину картинки показати, щоб умістилися карта й нафтові вишки в морі, але без зайвого моря. */
export function crop(map) {
  const land = (map.pixels - 2 * MARGIN) / map.pixels;
  const far = Math.max(land / 2, ...map.monuments.map(m => { const p = place(map, m); return Math.max(Math.abs(p.x - 0.5), Math.abs(p.y - 0.5)); }));
  return Math.min(1, far * 2 + 0.05);
}

export function duration(seconds) {
  const min = Math.round(seconds / 60);
  return min < 1 ? tr('менше хвилини') : tr`приблизно ${min} хв`;
}

/** Перегляд карти за seed. */
export function previewSection(s) {
  const url = `/servers/${s.id}/map-preview`;
  const shown = new Set(JSON.parse(localStorage.getItem('mapGroups') ?? '["main","small"]'));
  let state = null, map = null, basis = null, mine = null, limit = TILES, wake = () => {};

  const seed = h('input', { type: 'number', min: 1, max: MAX_SEED, step: 1, required: true, value: s.settings.seed || '' });
  const size = h('input', { type: 'number', min: 1000, max: 6000, step: 1, required: true, value: s.settings.worldSize, oninput: () => hint() });
  const need = h('p', { class: 'small dim' });
  const draw = h('button', { class: 'primary' }, tr('Показати карту'));
  const work = h('div', { class: 'stack map-work', hidden: true, role: 'status' });
  const failed = h('p', { class: 'notice bad', hidden: true, role: 'alert' });
  const live = h('div', { class: 'stack', hidden: true });
  const custom = h('p', { class: 'notice', hidden: true }, tr('Зараз сервер запускається з готовою картою, тому seed на неї не впливає. Тут можна подивитися звичайні карти.'));
  const view = h('div', { class: 'stack', hidden: true });
  const tiles = h('div', { class: 'stack', hidden: true });

  const form = h('form', { class: 'stack', onsubmit: e => { e.preventDefault(); start(); } },
    h('div', { class: 'fields' },
      h('label', { class: 'field' }, h('span', {}, 'Seed'), seed),
      h('label', { class: 'field' }, h('span', {}, tr('Розмір карти')), size)),
    h('div', { class: 'row' }, draw,
      h('button', { type: 'button', onclick: () => { seed.value = 1 + Math.floor(Math.random() * MAX_SEED); if (form.reportValidity()) start(); } }, tr('Випадковий seed'))),
    need);

  /** Час і памʼять для вибраного розміру: між сусідніми відомими значеннями. */
  function hint() {
    const all = state?.estimates, v = Number(size.value);
    if (!all || !(v >= 1000 && v <= 6000)) return need.replaceChildren();
    const i = Math.min(all.length - 2, Math.floor(v / 1000) - 1), k = (v - all[i].size) / 1000;
    const at = name => all[i][name] + (all[i + 1][name] - all[i][name]) * k;
    need.replaceChildren(tr`Карту малює сама гра на цьому ПК, без сторонніх сайтів: ${duration(at('seconds'))}, до ${gb(at('memoryMb'))} ГБ памʼяті. На цей час ПК буде дуже навантажений, гравці можуть помітити гальмування.`);
  }

  /** config: ще не збережені налаштування конструктора, без нього діють збережені. */
  async function start(config) {
    failed.hidden = true;
    const job = await run(draw, () => api('POST', url, { seed: Number(seed.value), size: Number(size.value), config }));
    if (!job) return;
    if (job.result) { await load(); show(job.result); } else { mine = job.id; wake(); }
  }

  async function load() {
    state = await api('GET', url);
    const active = state.jobs.filter(j => ['queued', 'starting', 'generating'].includes(j.state));
    mine ??= active.find(j => j.serverId === s.id)?.id ?? null;
    const job = state.jobs.find(j => j.id === mine);
    if (mine && !active.includes(job)) {
      mine = null;
      if (job?.result) show(job.result);
      else if (job?.state === 'failed') { failed.textContent = trServer(job.error); failed.hidden = false; }
    }
    hint(); drawWork(active, state.jobs.find(j => j.id === mine)); drawLive(); drawTiles();
    custom.hidden = !state.customMap;
    if (map && basis !== state.basis) show(map); // налаштування карти збережено або змінено
    if (!map && !mine) {
      const now = (ui.server() ?? s).settings;
      const current = state.maps.find(m => m.key === state.liveKey)
        ?? state.maps.find(m => m.basis === state.basis && m.seed === now.seed && m.size === now.worldSize);
      if (current) show(current);
    }
    return active.length > 0;
  }

  /** Стежить за чергою і станом сервера, доки сторінку відкрито. */
  async function poll() {
    let errors = 0;
    while (root.isConnected) {
      let busy = true;
      try { busy = await load(); errors = 0; }
      catch (e) { if (++errors >= 5) return toast(e.message, true); }
      await new Promise(done => { wake = done; setTimeout(done, busy ? 1500 : 10000); });
    }
  }

  function drawWork(active, job) {
    work.hidden = !job;
    if (!job) return;
    const ahead = active.filter(j => j.id < job.id).length;
    const left = job.estimate - job.elapsed;
    // Оцінка приблизна, тому смужка не доходить до кінця, доки карта не готова.
    const part = Math.min(0.96, job.elapsed / job.estimate);
    const text = job.state === 'queued' ? tr`У черзі. Попереду карт: ${ahead}`
      : job.state === 'starting' ? tr('Запускається гра…')
        : left > 0 ? tr`Гра створює карту. Лишилося ${duration(left)}` : tr('Гра створює карту. Це триває довше, ніж зазвичай…');
    const lit = Math.round(part * 40);
    work.replaceChildren(
      h('div', { class: 'row spread' }, h('span', {}, h('b', {}, `${job.seed}, ${job.size}`), ' ', text),
        act(tr('Скасувати'), 'link', () => api('POST', `/map-preview/jobs/${job.id}/cancel`))),
      h('div', { class: 'led', 'aria-hidden': 'true' }, Array.from({ length: 40 }, (_, i) => h('i', { class: i < lit ? 'on' : '' }))));
  }

  function drawLive() {
    const ready = state.maps.find(m => m.key === state.liveKey);
    live.hidden = !state.liveKey || (ready && ready.key === map?.key);
    if (live.hidden) return;
    live.replaceChildren(ready
      ? h('div', { class: 'row' }, h('button', { type: 'button', onclick: () => show(ready) }, tr('Поточна карта сервера')))
      : h('div', { class: 'row' }, h('button', { type: 'button', onclick: e => {
        const button = e.currentTarget, players = ui.server()?.players ?? 0;
        if (!players) return drawNow(button);
        const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr('Намалювати карту на сервері, де грають?')),
          h('p', {}, tr`Зараз на сервері гравців: ${players}. Доки сервер малюватиме карту, гра завмре для всіх, на великій карті це 10 секунд і більше.`),
          h('div', { class: 'row' }, h('button', { type: 'button', class: 'primary', onclick: () => { d.close(); drawNow(button); } }, tr('Намалювати')),
            h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
      } }, tr('Поточна карта сервера')),
        h('span', { class: 'small dim' }, tr('Намалює сервер, що зараз працює. Гра на цей час завмре: для великої карти це 10 секунд і більше.'))));
  }
  const drawNow = button => run(button, async () => { const m = await api('POST', `${url}/live`); await load(); show(m); });

  const same = m => m.basis === state.basis;
  const title = m => m.live ? tr('Поточна карта сервера') : `Seed ${m.seed}`;
  const image = (m, props) => h('img', { src: `/api/map-preview/${m.key}.png`, draggable: false, ...props });
  /** Показує середину картинки: розмір і зсув у відсотках рамки. */
  function fit(img, m) {
    const c = crop(m);
    img.style.width = `${100 / c}%`;
    img.style.left = img.style.top = `${(1 - 1 / c) * 50}%`;
    return img;
  }

  function show(m) {
    map = m;
    basis = state?.basis;
    const c = crop(m), at = v => `${((v - 0.5) / c + 0.5) * 100}%`;
    const marks = m.monuments.map(x => {
      const p = place(m, x), group = groupOf(x);
      const el = h('span', { class: `map-mark ${group}`, title: x.name, onclick: () => el.classList.toggle('open') }, h('i', {}), h('b', {}, x.name));
      el.style.left = at(p.x); el.style.top = at(p.y);
      if ((p.x - 0.5) / c > 0.3) el.classList.add('flip');
      el.dataset.group = group;
      return el;
    });
    const filter = () => marks.forEach(el => { el.hidden = !shown.has(el.dataset.group); });
    filter();
    const count = id => marks.filter(el => el.dataset.group === id).length;
    const names = [...new Set(m.monuments.filter(x => groupOf(x) === 'main').map(x => x.name))].join(', ');
    view.hidden = false;
    view.replaceChildren(...[
      h('div', { class: 'row spread' },
        h('div', {}, h('h3', {}, title(m)), h('p', { class: 'small dim' }, m.live ? tr`Seed ${m.seed}, розмір ${m.size}` : tr`Розмір ${m.size}`)),
        h('div', { class: 'row' },
          h('a', { href: `/api/map-preview/${m.key}.png`, target: '_blank', rel: 'noopener' }, tr('Відкрити картинку')),
          !m.live && same(m) && h('button', { type: 'button', class: 'primary', onclick: () => pick(m) }, tr('Взяти для вайпу')))),
      !m.live && !same(m) && h('p', { class: 'notice' }, tr('Цю карту намальовано з іншими налаштуваннями конструктора або до оновлення гри, тому на сервері вона була б іншою. Збережіть налаштування в конструкторі або намалюйте карту ще раз.')),
      h('div', { class: 'tags' }, h('div', { class: 'row', role: 'group', 'aria-label': tr('Памʼятки на карті') }, ORDER.filter(count).map(id =>
        h('label', {}, h('input', { type: 'checkbox', checked: shown.has(id), onchange: e => {
          e.target.checked ? shown.add(id) : shown.delete(id);
          localStorage.setItem('mapGroups', JSON.stringify([...shown])); filter();
        } }), h('i', { class: `map-dot ${id}` }), `${GROUPS.find(g => g.id === id).label()}: ${count(id)}`)))),
      h('div', { class: 'map-view' }, fit(image(m, { alt: names ? tr`Карта. Великі памʼятки: ${names}` : tr('Карта') }), m), marks)].filter(Boolean));
    if (state) { drawLive(); drawTiles(); }
  }

  function pick(m) {
    window.dispatchEvent(new CustomEvent('pick-seed', { detail: { serverId: s.id, seed: m.seed, size: m.size } }));
    toast(tr`Seed ${m.seed} вибрано для вайпу`);
  }

  function drawTiles() {
    const all = state.maps.filter(m => !m.live || m.key === state.liveKey);
    tiles.hidden = !all.length;
    // Без потреби не перемальовувати: інакше під час опитування губиться фокус.
    const key = JSON.stringify([all.map(m => m.key), map?.key, limit, state.basis]);
    if (tiles.dataset.key === key) return;
    tiles.dataset.key = key;
    tiles.replaceChildren(...[
      h('h3', {}, tr('Переглянуті карти')),
      h('div', { class: 'map-tiles' }, all.slice(0, limit).map(m => h('div', { class: 'map-tile' },
        h('button', { type: 'button', class: 'map-thumb', 'aria-pressed': String(m.key === map?.key), 'aria-label': `${title(m)}, ${m.size}`, onclick: () => { show(m); view.scrollIntoView({ block: 'nearest' }); } },
          fit(image(m, { alt: '', loading: 'lazy' }), m)),
        h('div', { class: 'row spread' },
          h('div', {}, h('b', {}, title(m)), h('div', { class: 'small dim' }, tr`Розмір ${m.size}, великих памʼяток: ${m.monuments.filter(x => groupOf(x) === 'main').length}`),
            !m.live && !same(m) && h('div', { class: 'small dim' }, tr('Інші налаштування або стара версія гри'))),
          !m.live && act(tr('Прибрати'), 'link', async () => {
            await api('DELETE', `/map-preview/${m.key}`);
            if (map?.key === m.key) { map = null; view.hidden = true; }
            await load();
          }))))),
      all.length > limit && h('button', { type: 'button', class: 'link', onclick: () => { limit += TILES; drawTiles(); } }, tr`Показати ще: ${all.length - limit}`)].filter(Boolean));
  }

  const root = card(h('h3', {}, tr('Перегляд карти')), custom, form, live, failed, work, view, tiles);
  if (s.state === 'notInstalled') return card(h('h3', {}, tr('Перегляд карти')), h('p', { class: 'dim' }, tr('Спершу встановіть сервер: карту малює сама гра.')));
  window.addEventListener('preview-map', function onPreview(e) {
    if (!root.isConnected) return window.removeEventListener('preview-map', onPreview);
    if (e.detail.serverId !== s.id) return;
    root.scrollIntoView({ block: 'start' });
    if (form.reportValidity()) start(e.detail.config);
  });
  // Перший запит має піти вже після того, як картку додано на сторінку.
  setTimeout(poll);
  return root;
}
