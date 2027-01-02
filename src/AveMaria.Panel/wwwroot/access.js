import { lang, tr, trServer } from './i18n.js';
import { act, api, card, h, openDialog, run, toast, ui } from './ui.js';

const ROLES = { admin: tr('Адміністратор'), moderator: tr('Модератор') };
const when = date => new Date(date).toLocaleString(lang, { day: 'numeric', month: 'short', hour: '2-digit', minute: '2-digit' });
const passwordField = (label, props, hint) => {
  const input = h('input', { type: 'password', required: true, maxLength: 200, ...props });
  return { input, node: h('label', { class: 'field' }, h('span', {}, label), input, hint && h('span', { class: 'small dim' }, hint)) };
};
const cancel = close => h('button', { type: 'button', onclick: close }, tr('Скасувати'));

/** Діалог із формою: submit повертає обіцянку, вдале виконання закриває діалог. */
function formDialog(title, label, fields, submit, done) {
  const ok = h('button', { class: 'primary' }, label);
  const d = openDialog(h('form', {
    class: 'stack',
    async onsubmit(e) { e.preventDefault(); if (await run(ok, submit, done)) d.close(); },
  }, h('h3', {}, title), fields, h('div', { class: 'row' }, ok, cancel(() => d.close()))));
}

function confirmDialog(title, text, label, action, done) {
  const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, title), h('p', {}, text),
    h('div', { class: 'row' }, act(label, 'danger', async () => { await action(); d.close(); }, done), cancel(() => d.close()))));
}

/** Зміна власного пароля. Доступна і модератору. */
export function changeOwnPassword() {
  const current = passwordField(tr('Теперішній пароль'), { autocomplete: 'current-password' });
  const next = passwordField(tr('Новий пароль'), { autocomplete: 'new-password', minLength: 12 }, tr('Щонайменше 12 символів'));
  formDialog(tr('Змінити свій пароль'), tr('Змінити пароль'), [current.node, next.node,
    h('p', { class: 'dim' }, tr('На інших пристроях доведеться ввійти ще раз.'))],
  () => api('POST', '/account/password', { current: current.input.value, password: next.input.value }), tr('Пароль змінено'));
}

/** Сторінка «Доступ»: користувачі, ролі, вхід з інших пристроїв. */
export function drawAccess(body) {
  const users = card(), remote = card(), logins = card();
  body.append(h('div', {}, h('h2', {}, tr('Доступ')), h('p', { class: 'dim small' }, tr('Хто може керувати серверами і з яких пристроїв.'))), users, remote, logins);

  async function load() {
    let data;
    try { data = await api('GET', '/access'); } catch (e) { return toast(e.message, true); }
    drawUsers(data); drawRemote(data); drawLogins(data);
  }
  const post = (method, path, value) => api(method, `/access${path}`, value).then(load);

  // ---- Користувачі ----

  function drawUsers({ users: list }) {
    users.replaceChildren(
      h('div', { class: 'row spread' }, h('h3', {}, tr('Користувачі')), h('button', { type: 'button', onclick: addUser }, tr('Додати користувача'))),
      h('p', { class: 'dim' }, tr('Адміністратор може все. Модератор бачить огляд, консоль і гравців, запускає, зупиняє й перезапускає сервери, виганяє й банить гравців, але не надсилає команд, не змінює налаштувань і не бачить файлів.')),
      h('div', {}, list.map(user => userRow(user, list))));
  }

  function userRow({ name, role }, list) {
    const url = `/users/${encodeURIComponent(name)}`, me = name === ui.user?.name;
    const lastAdmin = role === 'admin' && list.filter(u => u.role === 'admin').length === 1;
    const other = role === 'admin' ? 'moderator' : 'admin';
    return h('div', { class: 'item' },
      h('div', {}, h('b', {}, name), me && h('span', { class: 'dim' }, ` (${tr('це ви')})`), h('div', { class: 'small dim' }, ROLES[role])),
      h('div', { class: 'row' },
        h('button', { type: 'button', class: 'link', onclick: () => me ? changeOwnPassword() : resetPassword(name, url) }, tr('Змінити пароль')),
        !lastAdmin && h('button', { type: 'button', class: 'link', onclick: () => confirmDialog(
          other === 'admin' ? tr`Зробити «${name}» адміністратором?` : tr`Зробити «${name}» модератором?`,
          other === 'admin' ? tr('Адміністратор має повний доступ: може додавати моди, а мод уміє виконувати на цьому ПК будь-що.') : tr('Налаштування, файли й моди стануть недоступні. На всіх пристроях доведеться ввійти ще раз.'),
          tr('Змінити роль'), () => post('PUT', `${url}/role`, { role: other }), tr('Роль змінено')) }, other === 'admin' ? tr('Зробити адміністратором') : tr('Зробити модератором')),
        h('button', { type: 'button', class: 'link', onclick: () => confirmDialog(tr('Вийти на всіх пристроях?'),
          me ? tr('Ви лишитеся в панелі лише на цьому пристрої.') : tr`«${name}» доведеться ввійти ще раз на кожному пристрої.`,
          tr('Вийти на всіх пристроях'), () => post('POST', `${url}/signout`), tr('Готово')) }, tr('Вийти на всіх пристроях')),
        !lastAdmin && h('button', { type: 'button', class: 'link danger', onclick: () => confirmDialog(tr`Видалити користувача «${name}»?`,
          tr('Він одразу втратить доступ до панелі. Сервери це не зачепить.'), tr('Видалити'), () => post('DELETE', url), tr('Користувача видалено')) }, tr('Видалити'))));
  }

  const newPassword = () => passwordField(tr('Пароль'), { minLength: 12, autocomplete: 'new-password' }, tr('Щонайменше 12 символів. Не використовуйте пароль з інших сайтів.'));

  function addUser() {
    const name = h('input', { type: 'text', required: true, maxLength: 32, autocomplete: 'off', spellcheck: false });
    const role = h('select', {}, h('option', { value: 'moderator' }, ROLES.moderator), h('option', { value: 'admin' }, ROLES.admin));
    const password = newPassword();
    formDialog(tr('Новий користувач'), tr('Додати'), [
      h('label', { class: 'field' }, h('span', {}, tr('Імʼя')), name),
      h('label', { class: 'field' }, h('span', {}, tr('Роль')), role, h('span', { class: 'small dim' }, tr('Адміністратором робіть лише того, кому довіряєте цей ПК.'))), password.node,
    ], () => post('POST', '/users', { name: name.value, role: role.value, password: password.input.value }), tr('Користувача додано'));
  }

  function resetPassword(name, url) {
    const password = newPassword();
    formDialog(tr`Новий пароль для «${name}»`, tr('Змінити пароль'), [password.node, h('p', { class: 'dim' }, tr('На всіх пристроях доведеться ввійти ще раз.'))],
      () => post('PUT', `${url}/password`, { password: password.input.value }), tr('Пароль змінено'));
  }

  // ---- Інші пристрої ----

  function drawRemote({ remote: r, local }) {
    const port = h('input', { type: 'number', min: 1024, max: 65535, required: true, value: r.port, disabled: !local });
    const names = h('input', { type: 'text', value: r.names.join(', '), placeholder: 'pc.example.ts.net', disabled: !local, spellcheck: false });
    const read = enabled => ({ enabled, port: Number(port.value), names: names.value.split(/[\s,;]+/).filter(Boolean) });
    const save = h('button', {}, tr('Зберегти'));
    const toggle = h('button', { type: 'button', class: 'switch', role: 'switch', 'aria-checked': String(r.enabled), 'aria-label': tr('Доступ з інших пристроїв'), disabled: !local,
      onclick: () => r.enabled ? run(toggle, () => post('PUT', '/remote', read(false)), tr('Доступ з інших пристроїв вимкнено')) : confirmRemote(() => post('PUT', '/remote', read(true))) });
    remote.replaceChildren(...[
      h('div', { class: 'row spread' }, h('h3', {}, tr('Доступ з інших пристроїв')), toggle),
      h('p', { class: 'dim' }, r.enabled ? tr('Панель можна відкрити з телефона чи іншого ПК за адресами нижче. Зʼєднання зашифроване.') : tr('Вимкнено. Панель відкривається лише на цьому ПК.')),
      !local && h('p', { class: 'notice' }, tr('Змінити ці налаштування можна лише на ПК, де працює панель.')),
      r.error ? h('p', { class: 'notice bad' }, trServer(r.error)) : r.enabled && !r.listening && h('p', { class: 'notice bad' }, tr('Порт не відкрито. Вимкніть доступ і ввімкніть ще раз.')),
      r.enabled && addresses(r),
      h('form', { class: 'stack', onsubmit(e) { e.preventDefault(); run(save, () => post('PUT', '/remote', read(r.enabled)), tr('Збережено')); } },
        h('div', { class: 'fields' }, h('label', { class: 'field' }, h('span', {}, tr('Порт')), port),
          h('label', { class: 'field' }, h('span', {}, tr('Додаткові імена ПК')), names, h('span', { class: 'small dim' }, tr('Потрібні, лише якщо відкриваєте панель за іменем, а не за адресою з цифр.')))),
        local && h('div', {}, save)),
      r.enabled && certificate(r, local),
      r.enabled && firewall(r),
      dangers(),
    ].filter(Boolean));
  }

  function confirmRemote(enable) {
    const ok = h('button', { type: 'button', class: 'primary', onclick: async () => { if (await run(ok, enable, tr('Доступ з інших пристроїв увімкнено'))) d.close(); } }, tr('Увімкнути'));
    const d = openDialog(h('div', { class: 'stack' }, h('h3', {}, tr('Увімкнути доступ з інших пристроїв?')),
      h('p', {}, tr('Адміністратор панелі може запускати на цьому ПК будь-які моди. Хто дізнається його пароль, отримає ПК.')),
      h('ul', { class: 'plain' },
        h('li', {}, tr('З інших пристроїв можна ввійти лише з паролем від 12 символів. Якщо ваш коротший, спершу змініть його.')),
        h('li', {}, tr('Якщо Windows запитає про брандмауер, дозвольте доступ лише для мереж, яким довіряєте.')),
        h('li', {}, tr('Порт на роутері не відкривайте.'))),
      h('div', { class: 'row' }, ok, cancel(() => d.close()))));
  }

  const copyable = text => h('div', { class: 'copy' }, h('code', {}, text), h('button', { type: 'button', class: 'link', onclick: async () => {
    try { await navigator.clipboard.writeText(text); toast(tr('Скопійовано')); } catch { toast(tr('Не вдалося скопіювати. Виділіть текст і скопіюйте його самі.'), true); }
  } }, tr('Копіювати')));

  function addresses(r) {
    const hosts = [...r.addresses.map(a => [a.ip, a.network]), ...r.names.map(n => [n, '']), ...(r.machine ? [[r.machine, tr('назва цього ПК')]] : [])];
    return h('div', {}, h('b', {}, tr('Адреси для підключення')), hosts.map(([host, note]) => h('div', { class: 'address' }, copyable(`https://${host}:${r.port}`), h('span', { class: 'small dim' }, note))));
  }

  function certificate(r, local) {
    const file = h('input', { type: 'file', accept: '.pfx,.p12', hidden: true, onchange: () => { if (file.files[0]) own(file.files[0]); file.value = ''; } });
    return h('div', { class: 'stack' }, h('b', {}, tr('Сертифікат')),
      h('p', { class: 'dim' }, r.ownCertificate ? tr('Використовується ваш сертифікат.') : tr('Панель створила сертифікат сама, тому під час першого входу браузер покаже попередження. Відкрийте в ньому подробиці сертифіката і звірте відбиток SHA-256. Якщо він інший, не входьте: хтось підміняє зʼєднання.')),
      r.certificate && copyable(r.certificate.fingerprint.match(/../g).join(':')),
      r.certificate && h('p', { class: 'small dim' }, tr`Діє до ${new Date(r.certificate.until).toLocaleDateString(lang)}`),
      local && h('div', { class: 'row' },
        h('button', { type: 'button', onclick: () => confirmDialog(tr('Створити новий сертифікат?'), tr('Відбиток зміниться. На кожному пристрої браузер знову покаже попередження, і відбиток треба буде звірити.'),
          tr('Створити'), () => post('POST', '/certificate', {}), tr('Сертифікат створено')) }, tr('Створити новий')),
        h('button', { type: 'button', onclick: () => file.click() }, tr('Додати власний .pfx')), file));
  }

  function own(file) {
    const password = passwordField(tr('Пароль файлу'), { required: false, autocomplete: 'off' }, tr('Лишіть порожнім, якщо пароля немає.'));
    formDialog(tr`Сертифікат ${file.name}`, tr('Додати'), [password.node], async () => {
      const pfx = await new Promise((resolve, reject) => {
        const reader = new FileReader();
        reader.onload = () => resolve(reader.result.split(',')[1] ?? '');
        reader.onerror = () => reject(reader.error);
        reader.readAsDataURL(file);
      });
      await post('POST', '/certificate', { pfx, password: password.input.value });
    }, tr('Сертифікат додано'));
  }

  function firewall(r) {
    // Стара назва навмисно: за нею команда нижче прибирає вже створені правила.
    const rule = `"AveMaria ${r.port}"`;
    const command = from => `New-NetFirewallRule -DisplayName ${rule} -Direction Inbound -Action Allow -Protocol TCP -LocalPort ${r.port} -RemoteAddress ${from}`;
    return h('details', {}, h('summary', {}, tr('Інший пристрій не відкриває панель')), h('div', { class: 'stack' },
      h('p', {}, tr('Найчастіше заважає брандмауер Windows. Панель його не змінює. Відкрийте PowerShell від імені адміністратора і виконайте команду.')),
      h('p', { class: 'dim' }, tr('Дозволити лише пристрої домашньої мережі:')), copyable(command('LocalSubnet')),
      h('p', { class: 'dim' }, tr('Дозволити лише пристрої Tailscale:')), copyable(command('100.64.0.0/10')),
      h('p', { class: 'dim' }, tr('Прибрати дозвіл, коли він більше не потрібен:')), copyable(`Remove-NetFirewallRule -DisplayName ${rule}`),
      h('p', { class: 'dim' }, tr('Якщо не допомогло, перевірте, чи немає у брандмауері правила, яке забороняє Rust Server Manager PRO: заборона сильніша за дозвіл.'))));
  }

  const dangers = () => h('details', {}, h('summary', {}, tr('Як підключатися з інтернету')), h('div', { class: 'stack' },
    h('p', {}, tr('Використовуйте VPN, наприклад Tailscale або WireGuard. Панель тоді бачать лише ваші пристрої, і порт на роутері відкривати не треба.')),
    h('p', { class: 'notice' }, tr('Не відкривайте порт панелі на роутері. Його за лічені години знайдуть програми, які перебирають паролі та шукають помилки. Через панель можна запустити на ПК будь-яку програму, тож зламана панель означає зламаний ПК.'))));

  // ---- Журнал ----

  function drawLogins({ logins: list }) {
    const row = l => h('div', { class: 'item' },
      h('div', {}, h('b', {}, l.name || tr('невідоме імʼя')), h('div', { class: 'small dim' }, `${when(l.time)}, ${l.local ? tr('цей ПК') : l.address}`)),
      h('span', { class: 'badge ' + (l.ok ? 'ok' : 'bad') }, l.ok ? tr('Увійшов') : tr('Не вдалося')));
    const rest = list.slice(10);
    logins.replaceChildren(...[h('h3', {}, tr('Останні входи')),
      list.length ? h('div', {}, list.slice(0, 10).map(row)) : h('p', { class: 'dim' }, tr('Входів ще не було.')),
      rest.length && h('details', {}, h('summary', {}, tr`Показати ще ${rest.length}`), h('div', {}, rest.map(row)))].filter(Boolean));
  }

  load();
}
