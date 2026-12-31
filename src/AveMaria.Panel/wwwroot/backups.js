import { lang, tr, trServer } from './i18n.js';
import { scheduleCard } from './schedule.js';
import { act, api, card, h, isLive, openDialog, run, toast, ui } from './ui.js';

const REASONS = { manual: tr('Вручну'), schedule: tr('За розкладом'), wipe: tr('Перед вайпом'), update: tr('Перед оновленням'), restore: tr('Перед відновленням') };
const when = date => new Date(date).toLocaleString(lang, { dateStyle: 'medium', timeStyle: 'short' });
const size = bytes => {
  const mb = bytes / 1048576;
  return mb < 1000 ? tr`${mb.toLocaleString(lang, { maximumFractionDigits: mb < 10 ? 1 : 0 })} МБ` : tr`${(mb / 1024).toLocaleString(lang, { maximumFractionDigits: 1 })} ГБ`;
};

/** Вкладка «Копії». */
export function drawBackups(s, body) {
  const url = `/servers/${s.id}/backups`;
  const create = act(tr('Створити копію'), 'primary', async () => { await api('POST', url); await load(); });
  const progress = h('div', { class: 'backup-job', role: 'status', hidden: true });
  const error = h('p', { class: 'notice bad', role: 'alert', hidden: true });
  const list = h('div', {});
  let job = null, shown = '', loading = false;

  async function load() {
    if (loading) return;
    loading = true;
    try { show(await api('GET', url)); }
    catch (e) { if (!shown) toast(e.message, true); }
    finally { loading = false; }
  }

  function show(data) {
    if (job && !data.job && !data.error) toast(job.kind === 'restore' ? tr('Сервер відновлено з копії') : tr('Копію створено'));
    job = data.job;
    create.disabled = !!job;
    progress.hidden = !job;
    if (job) progress.replaceChildren(h('span', {}, trServer(job.text) || tr('Підготовка')), h('progress', { max: 100, value: job.percent, 'aria-label': trServer(job.text) || tr('Підготовка') }), h('span', { class: 'dim' }, `${job.percent}%`));
    error.hidden = !data.error;
    error.textContent = trServer(data.error) ?? '';
    if (document.activeElement !== keep) keep.value = data.keep;
    // Список перемальовуємо лише після змін, щоб не губити фокус на кнопках.
    const key = JSON.stringify([data.items, !!job]);
    if (key === shown) return;
    shown = key;
    list.replaceChildren(...(data.items.length ? data.items.map(row) : [h('p', { class: 'dim' }, tr('Копій ще немає.'))]));
  }

  function row(b) {
    const map = b.levelUrl ? tr('власна карта') : tr`карта ${b.worldSize}, seed ${b.seed}`;
    return h('div', { class: 'item' },
      h('div', {}, h('b', {}, when(b.created)),
        h('div', { class: 'small dim' }, (b.broken ? [tr('Файл пошкоджено'), size(b.size)] : [REASONS[b.reason] ?? trServer(b.reason), size(b.size), map]).join(', '))),
      h('div', { class: 'row' },
        !b.broken && h('button', { type: 'button', class: 'link', disabled: !!job, onclick: () => confirmRestore(b) }, tr('Відновити')),
        h('a', { class: 'backup-file', href: `/api${url}/${b.file}`, download: b.file }, tr('Завантажити')),
        h('button', { type: 'button', class: 'link danger', disabled: !!job, onclick: () => confirmDelete(b) }, tr('Видалити'))));
  }

  function confirmRestore(b) {
    const now = ui.server() ?? s, live = isLive(now);
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr`Відновити копію від ${when(b.created)}?`),
      h('p', {}, tr('Світ, гравці, server.cfg, плагіни, моди та їхні дані стануть такими, як у копії. Усе, що зʼявилося на сервері пізніше, зникне. Порти, ядра, памʼять і назва не зміняться.')),
      h('p', {}, tr('Спершу панель збереже копію поточного стану, тож відновлення можна буде скасувати.')),
      live && h('p', { class: 'notice' }, tr('Сервер зараз працює. Панель зупинить його, відновить копію і запустить знову. Гравців буде відключено.')),
      b.oxideVersion && !now.oxideVersion && h('p', { class: 'notice' }, tr('Копію зроблено з uMod, а зараз його немає. Щоб плагіни працювали, встановіть uMod на вкладці «Моди».')),
      h('p', { class: 'small dim' }, tr('Якщо після створення копії вийшло велике щомісячне оновлення Rust, гра може не прийняти старий світ і почати новий.')),
      h('div', { class: 'row' },
        act(live ? tr('Зупинити, відновити і запустити') : tr('Відновити'), 'primary', async () => { await api('POST', `${url}/${b.file}/restore`, { restart: live }); d.close(); await load(); }),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  function confirmDelete(b) {
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr('Видалити копію?')),
      h('p', {}, tr`Копію від ${when(b.created)} буде видалено з диска. Повернути її не вийде.`),
      h('div', { class: 'row' },
        act(tr('Видалити'), 'danger', async () => { await api('DELETE', `${url}/${b.file}`); d.close(); await load(); }, tr('Копію видалено')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  const keep = h('input', { type: 'number', min: 1, max: 365, required: true, onchange: () => {
    if (keep.reportValidity()) run(keep, () => api('PUT', `${url}/keep`, { keep: Number(keep.value) }), tr('Збережено'));
  } });
  const schedule = scheduleCard(s, 'backup', { title: tr('Копії за розкладом'), hint: tr('Сервер працює далі, гравців не відключає.') });
  schedule.append(h('label', { class: 'field backup-keep' }, h('span', {}, tr('Скільки останніх копій зберігати')), keep,
    h('span', { class: 'small dim' }, tr('Старіші копії за розкладом панель видалить сама. Решту копій видаляєте лише ви.'))));

  body.append(
    card(h('div', { class: 'row spread' }, h('h3', {}, tr('Резервні копії')), create),
      h('p', { class: 'dim' }, tr('У копії є світ, гравці, server.cfg, плагіни, моди та їхні налаштування й дані. Файлів самої гри немає.')),
      progress, error, list),
    schedule);
  ui.onTick(load);
  load();
}
