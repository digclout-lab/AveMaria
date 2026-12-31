import { lang, tr } from './i18n.js';
import { act, api, card, h, openDialog, run, toast } from './ui.js';

const DAYS = [1, 2, 3, 4, 5, 6, 0]; // тиждень починається з понеділка
const dayName = (d, style = 'short') => new Date(2024, 0, 7 + d).toLocaleDateString(lang, { weekday: style }); // 7 січня 2024: неділя
const when = date => new Date(date).toLocaleString(lang, { weekday: 'short', day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });

/**
 * Розклад однієї дії: список, додавання, зміна, пропуск найближчого запуску.
 * kind     назва дії, зареєстрована на сервері через Scheduler.Handle
 * title, hint
 * warn     типовий текст попередження гравців, {0} це хвилини. Без нього попереджень немає
 * options  (значення) => ({ node, read }): власні поля дії. read() повертає обʼєкт для сервера
 * describe (значення) => короткий опис власних полів у списку
 */
export function scheduleCard(s, kind, { title, hint, warn, options, describe }) {
  const url = `/servers/${s.id}/schedule`;
  const list = h('div', {});

  async function load() {
    let all;
    try { all = await api('GET', url); } catch (e) { return toast(e.message, true); }
    const own = all.filter(x => x.item.kind === kind);
    list.replaceChildren(...(own.length ? own.map(row) : [h('p', { class: 'dim' }, tr('Розкладу ще немає.'))]));
  }

  const put = item => api('PUT', url, item).then(load);

  function row({ item, next }) {
    const skipped = item.skip && item.skip === next;
    const days = item.days.length ? DAYS.filter(d => item.days.includes(d)).map(d => dayName(d)).join(', ') : tr('щодня');
    return h('div', { class: item.enabled ? 'item' : 'item off' },
      h('div', {}, h('b', {}, `${item.time}, ${days}`),
        h('div', { class: 'small dim' }, [describe?.(item.options ?? {}), !item.enabled ? tr('вимкнено') : skipped ? tr`${when(next)}: пропустити` : tr`Наступний раз: ${when(next)}`].filter(Boolean).join('. '))),
      h('div', { class: 'row' },
        item.enabled && act(skipped ? tr('Не пропускати') : tr('Пропустити найближчий'), 'link', async () => { await api('POST', `${url}/${item.id}/skip`); await load(); }),
        h('button', { type: 'button', class: 'link', onclick: () => edit(item) }, tr('Редагувати')),
        h('button', { type: 'button', class: 'switch', role: 'switch', 'aria-checked': String(item.enabled), 'aria-label': `${item.time}, ${days}`, onclick: e => run(e.currentTarget, () => put({ ...item, enabled: !item.enabled })) }),
        act(tr('Видалити'), 'link danger', async () => { await api('DELETE', `${url}/${item.id}`); await load(); })));
  }

  function edit(item) {
    const value = item ?? { kind, days: [], time: '05:00', enabled: true, warn: !!warn, message: warn ?? '', options: null };
    const time = h('input', { type: 'time', required: true, value: value.time });
    const days = DAYS.map(d => h('input', { type: 'checkbox', value: String(d), checked: !value.days.length || value.days.includes(d) }));
    const warning = warn && h('input', { type: 'checkbox', class: 'switch', role: 'switch', checked: value.warn, onchange: () => { text.hidden = !warning.checked; } });
    const message = h('input', { type: 'text', maxLength: 200, value: value.message || warn || '' });
    const text = h('label', { class: 'field', hidden: !value.warn }, h('span', {}, tr('Повідомлення в чаті')), message, h('span', { class: 'small dim' }, tr('Замість {0} панель підставить, скільки хвилин лишилося.')));
    const own = options?.(value.options ?? {});
    const ok = h('button', { class: 'primary' }, tr('Зберегти'));
    const d = openDialog(h('form', {
      class: 'stack',
      async onsubmit(e) {
        e.preventDefault();
        const picked = days.filter(x => x.checked).map(x => Number(x.value));
        if (!picked.length) return toast(tr('Виберіть хоча б один день.'), true);
        const saved = await run(ok, () => put({
          ...value, time: time.value, days: picked.length === 7 ? [] : picked,
          warn: !!warning?.checked, message: message.value.trim(), options: own?.read() ?? null,
        }), tr('Розклад збережено'));
        if (saved) d.close();
      },
    },
    h('h3', {}, title),
    h('label', { class: 'field' }, h('span', {}, tr('Час')), time),
    h('fieldset', { class: 'days' }, h('legend', {}, tr('Дні')), h('div', { class: 'row' }, days.map((x, i) => h('label', { class: 'check', title: dayName(DAYS[i], 'long') }, x, dayName(DAYS[i]))))),
    own?.node,
    warning && h('label', { class: 'check' }, warning, tr('Попередити гравців за 15, 5 і 1 хвилину')),
    warn && text,
    h('div', { class: 'row' }, ok, h('button', { type: 'button', onclick: () => d.close() }, tr('Скасувати')))));
  }

  load();
  return card(h('div', { class: 'row spread' }, h('h3', {}, title), h('button', { type: 'button', onclick: () => edit(null) }, tr('Додати розклад'))),
    hint && h('p', { class: 'dim' }, hint), list);
}
