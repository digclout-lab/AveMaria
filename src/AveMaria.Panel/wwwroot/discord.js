import { lang, tr } from './i18n.js';
import { act, api, card, h, openDialog, run, toast } from './ui.js';

// Повідомлення надсилає сервер, коли сторінка закрита, тому їхні тексти зберігаємо разом із вебхуком.
const kinds = () => [
  ['started', tr('Запуск'), tr('{0}: сервер працює.')],
  ['stopped', tr('Зупинка'), tr('{0}: сервер зупинено.')],
  ['crashed', tr('Збій'), tr('{0}: сервер несподівано завершився, код {1}.')],
  ['wiped', tr('Вайп'), tr('{0}: вайп виконано.')],
  ['updated', tr('Оновлення'), tr('{0}: сервер оновлено.')],
  // Причину помилки панель знає лише українською.
  ['failed', tr('Помилка'), lang === 'uk' ? '{0}: помилка. {1}' : tr('{0}: помилка. Подробиці в консолі сервера.')],
];

/** Сповіщення в Discord. */
export function discordSection(s) {
  const url = `/servers/${s.id}/discord`;
  const all = kinds();
  const webhook = h('input', { type: 'password', autocomplete: 'off', spellcheck: false, maxLength: 300 });
  const boxes = all.map(([kind]) => h('input', { type: 'checkbox', value: kind }));
  const ok = h('button', { class: 'primary' }, tr('Зберегти'));
  const remove = h('button', { type: 'button', class: 'link danger', hidden: true, onclick: confirmRemove }, tr('Вимкнути сповіщення'));

  function show(state) {
    webhook.value = '';
    webhook.placeholder = state.webhook ?? 'https://discord.com/api/webhooks/…';
    boxes.forEach(b => { b.checked = !state.webhook || state.events.includes(b.value); });
    remove.hidden = !state.webhook;
  }

  function confirmRemove() {
    const d = openDialog(h('h3', {}, tr('Вимкнути сповіщення?')),
      h('p', {}, tr('Панель забуде адресу вебхука. Щоб увімкнути сповіщення знову, її доведеться вставити ще раз.')),
      h('div', { class: 'row' },
        act(tr('Вимкнути сповіщення'), 'danger', async () => { await api('DELETE', url); show({ webhook: null, events: [] }); d.close(); }, tr('Сповіщення вимкнено')),
        h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати'))));
  }

  api('GET', url).then(show, e => toast(e.message, true));
  return card(h('h3', {}, tr('Сповіщення в Discord')), h('form', {
    class: 'stack',
    async onsubmit(e) {
      e.preventDefault();
      await run(ok, async () => show(await api('PUT', url, {
        webhook: webhook.value.trim(), events: boxes.filter(b => b.checked).map(b => b.value),
        texts: Object.fromEntries(all.map(([kind, , text]) => [kind, text])),
      })), tr('Сповіщення збережено'));
    },
  },
  h('label', { class: 'field' }, h('span', {}, tr('Адреса вебхука')), webhook,
    h('span', { class: 'small dim' }, tr('У Discord відкрийте налаштування каналу, «Інтеграції», «Вебхуки», створіть вебхук і скопіюйте його адресу. Нікому її не показуйте: з нею будь-хто може писати у ваш канал.'))),
  h('fieldset', { class: 'discord-events' }, h('legend', {}, tr('Про що повідомляти')),
    h('div', { class: 'row' }, all.map(([, label], i) => h('label', { class: 'check' }, boxes[i], label)))),
  h('p', { class: 'small dim' }, tr('Повідомлення будуть мовою, яку вибрано в панелі, коли ви натискаєте «Зберегти».')),
  h('div', { class: 'row' }, ok,
    act(tr('Надіслати тестове'), '', () => api('POST', `${url}/test`, { webhook: webhook.value.trim(), text: tr('{0}: тестове повідомлення. Сповіщення працюють.') }), tr('Тестове повідомлення надіслано')),
    remove)));
}
