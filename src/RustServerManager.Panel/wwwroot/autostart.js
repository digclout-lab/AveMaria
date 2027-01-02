import { tr } from './i18n.js';
import { act, api, card, h, run, toast } from './ui.js';

/** Запуск разом із Windows. */
export function autostartSection(s) {
  const note = h('div', { class: 'stack' });
  const toggle = (label, checked, save) => {
    const input = h('input', { type: 'checkbox', class: 'switch', role: 'switch', checked, async onchange() {
      const wanted = input.checked;
      if (!await run(input, () => save(wanted))) input.checked = !wanted;
    } });
    return { input, node: h('label', { class: 'check' }, input, label) };
  };

  const panel = toggle(tr('Запускати панель разом із Windows'), false, async enabled => show(await api('PUT', '/autostart', { enabled })));
  const server = toggle(tr('Запускати цей сервер разом із панеллю'), s.autoStart, enabled => api('PUT', `/servers/${s.id}/autostart`, { enabled }));

  function show(state) {
    panel.input.checked = state.enabled;
    panel.input.disabled = !state.available;
    note.replaceChildren(...[
      !state.available && h('p', { class: 'small dim' }, tr('Вимикач працює лише в зібраній програмі RustServerManagerPRO.exe.')),
      state.blocked && h('p', { class: 'notice' }, tr('Автозапуск Rust Server Manager PRO вимкнено у Windows. Увімкніть його в Диспетчері завдань на вкладці «Автозапуск».')),
      state.other && h('div', { class: 'notice stack' },
        h('p', {}, state.otherMissing ? tr`Windows шукає панель у теці, де її вже немає: ${state.other}` : tr`Разом із Windows запускається інша копія панелі: ${state.other}`),
        state.available && h('div', { class: 'row' },
          act(tr('Запускати цю копію'), '', async () => show(await api('PUT', '/autostart', { enabled: true }))),
          act(tr('Прибрати запис'), 'link', async () => show(await api('PUT', '/autostart', { enabled: false }))))),
    ].filter(Boolean));
    return true;
  }

  panel.input.disabled = true;
  api('GET', '/autostart').then(show, e => toast(e.message, true));
  return card(h('h3', {}, tr('Автозапуск')),
    panel.node, h('p', { class: 'small dim' }, tr('Панель відкриється без вікна браузера, щойно ви ввійдете у Windows. Її значок буде біля годинника.')), note,
    server.node, h('p', { class: 'small dim' }, tr('Панель запускає сервери по черзі, один раз після входу у Windows. Якщо ви зупините сервер, а потім оновите чи знову відкриєте панель, він лишиться зупиненим.')));
}
