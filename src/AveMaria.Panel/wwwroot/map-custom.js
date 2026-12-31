import { lang, tr, trServer } from './i18n.js';
import { act, api, card, h, isLive, openDialog, run, ui } from './ui.js';

const mb = bytes => (bytes / 1048576).toLocaleString(lang, { maximumFractionDigits: 1 });

/** Власна карта за посиланням. */
export function customSection(s) {
  const url = `/servers/${s.id}/map/custom`;
  const now = h('div', { class: 'custom-now' });
  const input = h('input', { type: 'url', required: true, maxLength: 1000, placeholder: 'https://example.com/island.map', autocomplete: 'off', spellcheck: false });
  const problem = h('p', { class: 'notice bad', role: 'alert', hidden: true });
  const check = h('button', { class: 'primary' }, tr('Перевірити й поставити'));

  function show(levelUrl) {
    now.replaceChildren(...(levelUrl ? [
      h('div', {}, h('div', { class: 'small dim' }, tr('Вибрано власну карту')), h('code', {}, levelUrl)),
      h('button', { type: 'button', onclick: () => confirmNormal(levelUrl) }, tr('Повернутися до звичайної карти')),
    ] : [h('p', { class: 'dim' }, tr('Вибрано звичайну карту, її генерує гра.'))]));
  }

  const later = () => isLive(ui.server() ?? s) && h('p', {}, tr('Сервер працює на старій карті, доки ви його не перезапустите.'));

  function confirmCustom(map) {
    const d = openDialog(h('div', { class: 'stack' },
      h('h3', {}, tr`Поставити карту «${map.world}»?`),
      h('p', { class: 'custom-link' }, h('code', {}, map.url), map.size !== null && h('span', { class: 'dim' }, ' ', tr`${mb(map.size)} МБ`)),
      map.warnings.map(w => h('p', { class: 'notice' }, trServer(w))),
      h('p', {}, map.saved ? tr('Світ теперішньої карти лишиться на диску.') : tr('Нова карта починає новий світ, без старих будівель і речей. Старий світ лишиться на диску.')),
      later(),
      h('div', { class: 'row' },
        act(tr('Поставити карту'), 'primary', async () => { await api('PUT', url, { url: map.url }); d.close(); input.value = ''; show(map.url); }, tr('Карту змінено')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  function confirmNormal(levelUrl) {
    const d = openDialog(h('div', { class: 'stack' },
      h('h3', {}, tr('Повернутися до звичайної карти?')),
      h('p', {}, tr('Сервер завантажить карту за типом, розміром і seed із налаштувань. Світ власної карти лишиться на диску й повернеться, якщо знову вказати це посилання:')),
      h('p', { class: 'custom-link' }, h('code', {}, levelUrl)),
      later(),
      h('div', { class: 'row' },
        act(tr('Повернутися до звичайної карти'), 'primary', async () => { await api('DELETE', url); d.close(); show(''); }, tr('Карту змінено')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  show(s.settings.levelUrl);
  return card(h('h3', {}, tr('Власна карта')),
    h('p', { class: 'dim' }, tr('Карта з RustEdit або завантажена з інтернету. Викладіть файл .map на сайт, у Dropbox чи Google Drive і вставте посилання.')),
    now,
    h('form', {
      class: 'stack',
      async onsubmit(e) {
        e.preventDefault();
        problem.hidden = true;
        // Помилка лишається під полем, доки людина виправляє посилання, тож сповіщення не потрібне.
        await run(check, async () => {
          try { confirmCustom(await api('POST', `${url}/check`, { url: input.value.trim() })); }
          catch (err) { problem.textContent = err.message; problem.hidden = false; }
        });
      },
    },
    h('label', { class: 'field' }, h('span', {}, tr('Посилання на файл .map')), input), problem, h('div', {}, check)),
    h('details', { class: 'small' }, h('summary', {}, tr('Чому не можна вказати файл із цього компʼютера')),
      h('p', { class: 'dim' }, tr('Кожен гравець завантажує карту сам за тим самим посиланням. Файл із вашого диска відкриє лише сервер, а гравці не зайдуть.')),
      h('p', { class: 'dim' }, tr('Якщо змінили саму карту, викладіть її під новою назвою файлу. За назвою гра впізнає збережений світ, а карту за старим посиланням удруге не завантажує.'))));
}
