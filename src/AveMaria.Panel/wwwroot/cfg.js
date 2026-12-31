// server.cfg: опис відомих параметрів і редагування файлу рядок за рядком.
// Назви й типові значення взято з команди «find .» справжнього сервера.

import { tr } from './i18n.js';

const bool = (key, label, def, hint) => ({ key, label, def: String(def), hint, type: 'bool' });
const num = (key, label, def, hint, min = 0, max) => ({ key, label, def: String(def), hint, type: 'num', min, max });
const int = (key, label, def, hint, min = 0, max) => ({ ...num(key, label, def, hint, min, max), type: 'int' });
const text = (key, label, hint, url = false) => ({ key, label, def: '', hint, type: 'text', url });
const pick = (key, label, def, hint, options) => ({ key, label, def, hint, type: 'pick', options });

// https://wiki.facepunch.com/rust/server-browser-tags
// one: з групи діє лише один тег, інакше пошук серверів у грі працює неправильно.
export const TAGS = [
  { title: tr('Вайп'), one: true, tags: [['monthly', tr('Щомісяця')], ['biweekly', tr('Раз на два тижні')], ['weekly', tr('Щотижня')]] },
  { title: tr('Складність'), one: true, tags: [['vanilla', 'Vanilla'], ['softcore', 'Softcore'], ['hardcore', 'Hardcore']] },
  { title: tr('Регіон'), one: true, tags: [['EU', tr('Європа')], ['NA', tr('Північна Америка')], ['SA', tr('Південна Америка')], ['WA', tr('Західна Азія')], ['EA', tr('Східна Азія')], ['OC', tr('Океанія')], ['AF', tr('Африка')]] },
  { title: tr('Тип гри'), tags: [['pve', 'PvE'], ['roleplay', tr('Рольова гра')], ['creative', tr('Творчість')], ['minigame', tr('Мініігри')], ['training', tr('Бойове тренування')], ['battlefield', 'Battlefield'], ['broyale', tr('Королівська битва')], ['builds', tr('Будівництво')], ['primitive', 'Primitive']] },
];
const TAG_NAMES = new Map(TAGS.flatMap(g => g.tags).map(([v]) => [v.toLowerCase(), v]));

export const splitTags = value => [...new Set(value.split(',').map(t => t.trim()).filter(Boolean).map(t => TAG_NAMES.get(t.toLowerCase()) ?? t))];
/** Вмикає або вимикає тег. Новий тег замінює інший із тієї самої групи. */
export function toggleTag(value, tag, on) {
  const rivals = TAGS.find(g => g.one && g.tags.some(([v]) => v === tag))?.tags.map(([v]) => v) ?? [];
  const rest = splitTags(value).filter(t => t !== tag && !(on && rivals.includes(t)));
  return (on ? [...rest, tag] : rest).join(',');
}

export const GROUPS = [
  { title: tr('Гра'), items: [
    pick('server.gamemode', tr('Режим гри'), '', tr('Діє після перезапуску'), [['', tr('Звичайний')], ['softcore', 'Softcore'], ['hardcore', 'Hardcore']]),
    bool('server.pve', tr('Режим PvE'), false, tr('Гравці не можуть шкодити одне одному')),
    int('relationshipmanager.maxteamsize', tr('Гравців у команді'), 8, tr('0 вимикає команди')),
    int('server.max_sleeping_bags', tr('Спальників на гравця'), 15),
    bool('server.radiation', tr('Радіація на памʼятках'), true),
    bool('craft.instant', tr('Миттєве створення предметів'), false),
    bool('server.woundingenabled', tr('Поранення перед смертю'), true, tr('Якщо вимкнути, гравець одразу помирає')),
  ] },
  { title: tr('Будівлі та руйнування'), items: [
    num('decay.scale', tr('Швидкість руйнування'), 1, tr('0 вимикає руйнування, 2 подвоює')),
    bool('decay.upkeep', tr('Плата за утримання бази'), true),
    int('decay.upkeep_period_minutes', tr('Період утримання, хвилин'), 1440, tr('На скільки вистачає однієї плати'), 1),
    bool('server.stability', tr('Стійкість будівель'), true, tr('Якщо вимкнути, будівлі не падають без опори')),
  ] },
  { title: tr('Події'), items: [
    bool('server.events', tr('Автоматичні події'), true, tr('Гелікоптер, скидання вантажу, корабель')),
    bool('cargoship.event_enabled', tr('Вантажний корабель'), true),
    bool('bradley.enabled', tr('Танк Bradley'), true),
    num('bradley.respawndelayminutes', tr('Повернення Bradley, хвилин'), 60, tr('Після знищення')),
    num('hackablelockedcrate.requiredhackseconds', tr('Злам замкненого ящика, секунд'), 900),
    num('heli.bulletdamagescale', tr('Шкода від гелікоптера'), 1, tr('Множник')),
  ] },
  { title: tr('Час і погода'), items: [
    bool('env.progresstime', tr('Час доби змінюється'), true, tr('Якщо вимкнути, час зупиниться')),
    num('weather.clear_chance', tr('Імовірність ясної погоди'), 0.9, tr('Від 0 до 1'), 0, 1),
    num('weather.rain_chance', tr('Імовірність дощу'), 0.08, tr('Від 0 до 1'), 0, 1),
    num('weather.fog_chance', tr('Імовірність туману'), 0.03, tr('Від 0 до 1'), 0, 1),
    num('weather.storm_chance', tr('Імовірність бурі'), 0.02, tr('Від 0 до 1'), 0, 1),
  ] },
  { title: tr('Шкода'), items: [
    num('server.bulletdamage', tr('Кулі'), 1, tr('Множник для всієї шкоди від куль')),
    num('server.arrowdamage', tr('Стріли'), 1, tr('Множник')),
    num('server.meleedamage', tr('Ближній бій'), 1, tr('Множник')),
    num('server.pvpbulletdamagemultiplier', tr('Кулі проти гравців'), 1, tr('Додатковий множник')),
    num('server.pvebulletdamagemultiplier', tr('Кулі проти NPC і тварин'), 1, tr('Додатковий множник')),
  ] },
  { title: tr('Предмети'), items: [
    num('server.itemdespawn', tr('Предмети на землі зникають, секунд'), 300, undefined, 1),
    num('server.corpsedespawn', tr('Тіла гравців зникають, секунд'), 300, undefined, 1),
    num('server.npccorpsedespawn', tr('Тіла NPC зникають, секунд'), 600, undefined, 1),
    bool('server.dropitems', tr('Предмети випадають після смерті'), true),
  ] },
  { title: tr('Тварини'), note: tr('Кількість на квадратний кілометр'), items: [
    num('bear.population', tr('Ведмеді'), 2), num('polarbear.population', tr('Білі ведмеді'), 1),
    num('boar.population', tr('Кабани'), 5), num('stag.population', tr('Олені'), 3),
    num('chicken.population', tr('Кури'), 3), num('ridablehorse.population', tr('Коні'), 2),
  ] },
  { title: tr('Транспорт'), note: tr('Щільність появи на карті'), items: [
    num('minicopter.population', tr('Мінікоптери'), 0), num('modularcar.population', tr('Автомобілі'), 3),
    num('motorrowboat.population', tr('Моторні човни'), 1), num('hotairballoon.population', tr('Повітряні кулі'), 1),
  ] },
  { title: tr('Чат'), items: [
    bool('chat.enabled', tr('Чат'), true),
    bool('chat.globalchat', tr('Загальний чат'), true),
    bool('chat.localchat', tr('Локальний чат'), false, tr('Чують лише гравці поруч')),
    num('chat.localchatrange', tr('Дальність локального чату, метрів'), 100),
  ] },
  { title: tr('Неактивні гравці'), items: [
    pick('server.idlekickmode', tr('Кого відключати'), '1', undefined, [['0', tr('Нікого')], ['1', tr('Усіх, крім адміністраторів')], ['2', tr('Усіх')]]),
    int('server.idlekick', tr('Відключати через, хвилин'), 30, tr('0 вимикає')),
  ] },
  { title: tr('Сторінка сервера'), items: [
    text('server.headerimage', tr('Банер'), tr('Посилання на зображення'), true),
    text('server.logoimage', tr('Логотип'), tr('Посилання на зображення'), true),
    text('server.url', tr('Сайт'), tr('Посилання'), true),
    { key: 'server.tags', label: tr('Теги'), def: '', type: 'tags', hint: tr('За ними гравці шукають сервер. Гра показує у списку до 4 тегів') },
    text('server.motd', tr('Повідомлення дня')),
  ] },
  { title: tr('Продуктивність'), items: [
    int('fps.limit', tr('Ліміт FPS сервера'), 240, undefined, 1),
    int('server.tickrate', tr('Тактів за секунду'), 10, tr('Більше значення сильніше навантажує процесор'), 1),
  ] },
];

const POPULATION = tr('Кількість на квадратний кілометр');
/** Рівень «Розширений»: додається до груп вище. */
export const ADVANCED = [
  { title: tr('Поранення і смерть'), items: [
    bool('server.crawlingenabled', tr('Поранені можуть повзти'), true),
    num('server.woundedrecoverchance', tr('Шанс піднятися самому'), 0.2, tr('Для тих, хто повзе. Від 0 до 1'), 0, 1),
    num('server.incapacitatedrecoverchance', tr('Шанс отямитися непритомним'), 0.1, tr('Від 0 до 1'), 0, 1),
    bool('server.corpses', tr('Тіла після смерті'), true, tr('Якщо вимкнути, предмети одразу падають на землю')),
    bool('player.dropbackpackondeath', tr('Рюкзак випадає після смерті'), true),
    bool('player.keepteaondeath', tr('Дія чаю лишається після смерті'), false),
    num('server.respawntimeadditionbag', tr('Довша перезарядка спальника, секунд'), 0),
    num('server.respawntimeadditionbed', tr('Довша перезарядка ліжка, секунд'), 0),
    num('server.metabolismtick', tr('Швидкість голоду і спраги'), 1, tr('Множник')),
  ] },
  { title: tr('База і доступ'), items: [
    num('decayentity.demolish_seconds', tr('Знесення своїх блоків, секунд'), 600, tr('Скільки часу після будівництва блок можна знести')),
    int('server.max_tool_cupboards', tr('Шаф на гравця'), 0, tr('0 знімає обмеження')),
    int('server.max_privilege_auths', tr('Гравців з доступом до однієї шафи'), 200, undefined, 1),
    int('codelock.maxfailedattempts', tr('Спроб вгадати код замка'), 8, undefined, 1),
    num('codelock.lockoutcooldown', tr('Блокування після невдалих спроб, секунд'), 900),
    bool('decay.upkeep_group_scaling', tr('Утримання дорожче для великих груп'), true),
    num('decay.upkeep_grief_protection', tr('Захист без шафи, хвилин'), 1440, tr('Скільки діє утримання після знищення шафи')),
  ] },
  { title: tr('Руйнування без утримання, годин'), items: [
    num('decay.duration_twig', tr('Гілки'), 1), num('decay.duration_wood', tr('Дерево'), 3),
    num('decay.duration_stone', tr('Камінь'), 5), num('decay.duration_metal', tr('Метал'), 8),
    num('decay.duration_toptier', tr('Високоякісний метал'), 12),
    num('decay.duration_override', tr('Для всіх матеріалів'), 0, tr('0: діють значення вище')),
    num('decay.delay_override', tr('Затримка перед початком'), 0),
  ] },
  { title: tr('Дослідження'), items: [
    num('server.defaultblueprintresearchcost', tr('Ціна простих креслень, металобрухту'), 10),
    num('server.workbenchtaxrate1', tr('Націнка верстака 1 рівня, %'), 0), num('server.workbenchtaxrate2', tr('Націнка верстака 2 рівня, %'), 0),
    num('server.workbenchtaxrate3', tr('Націнка верстака 3 рівня, %'), 0),
  ] },
  { title: 'NPC', items: [
    bool('ai.npc_enable', tr('NPC на сервері'), true),
    num('ai.npchealthmultiplier', tr('Здоровʼя NPC'), 1, tr('Множник')),
    bool('ai.scientist_spawners_enabled', tr('Науковці на карті'), true),
    bool('ai.npc_spawn_on_cargo_ship', tr('NPC на вантажному кораблі'), true),
    bool('ai.npc_spawn_on_junkpile', tr('NPC біля купи сміття'), true),
    num('ai.npc_junkpilespawn_chance', tr('Імовірність NPC біля купи сміття'), 0.07, tr('Від 0 до 1'), 0, 1),
    num('server.npcammolootmultiplier', tr('Набої у здобичі NPC'), 1, tr('Множник')),
  ] },
  { title: tr('Події докладніше'), items: [
    num('heli.lifetimeminutes', tr('Гелікоптер літає, хвилин'), 30), int('heli.guns', tr('Гармати гелікоптера'), 1, tr('0 вимикає')),
    num('cargoship.event_duration_minutes', tr('Корабель на карті, хвилин'), 50), int('cargoship.loot_rounds', tr('Хвиль здобичі на кораблі'), 3),
    bool('cargoship.should_dock', tr('Корабель заходить у порт'), true),
    num('hackablelockedcrate.decayseconds', tr('Замкнений ящик зникає, секунд'), 7200, tr('Якщо його ніхто не зламує')),
    bool('travellingvendor.should_spawn', tr('Мандрівний торговець'), true),
    num('mlrs.brokendownminutes', tr('Перезарядка MLRS, хвилин'), 20),
    bool('deepsea.enabled', tr('Глибоке море'), true, tr('Діє після перезапуску')),
    bool('halloween.enabled', tr('Подія до Гелловіну'), false),
    bool('xmas.enabled', tr('Різдвяна подія'), false, tr('У свій сезон гра вмикає її сама')),
  ] },
  { title: tr('Поява ресурсів і здобичі'), note: tr('Мінімум діє на порожньому сервері, максимум на повному'), items: [
    num('spawn.min_rate', tr('Мінімальна швидкість появи'), 0.5), num('spawn.max_rate', tr('Максимальна швидкість появи'), 1),
    num('spawn.min_density', tr('Мінімальна кількість'), 0.5), num('spawn.max_density', tr('Максимальна кількість'), 1),
    num('spawn.tick_populations', tr('Перевіряти кожні, секунд'), 60, tr('Менше значення сильніше навантажує процесор'), 1),
  ] },
  { title: tr('Ферма'), items: [
    num('server.planttickscale', tr('Швидкість росту рослин'), 1, tr('Множник')),
    num('server.composterupdateinterval', tr('Компостер працює кожні, секунд'), 300, undefined, 1),
    bool('server.foodspoiling', tr('Їжа псується'), true),
    bool('fishing.disableoverfishing', tr('Риба не закінчується'), false),
  ] },
  { title: tr('Дикі тварини'), note: POPULATION, items: [
    num('wolf2.population', tr('Вовки'), 2), num('crocodile.population', tr('Крокодили'), 1), num('tiger.population', tr('Тигри'), 0.5),
    num('panther.population', tr('Пантери'), 0.5), num('snakehazard.population', tr('Змії'), 5),
    num('zombie.population', tr('Зомбі'), 0), num('halloween.scarecrowpopulation', tr('Опудала'), 0),
  ] },
  { title: tr('Транспорт докладніше'), items: [
    num('scraptransporthelicopter.population', tr('Транспортні гелікоптери'), 0, tr('Щільність появи на карті')),
    num('rhib.rhibpopulation', 'RHIB', 0, tr('Щільність появи на карті')),
    num('traincar.population', tr('Вагони'), 2.3, tr('Щільність появи на карті')),
    num('playerhelicopter.outsidedecayminutes', tr('Гелікоптер руйнується просто неба, хвилин'), 480, undefined, 1),
    num('modularcar.outsidedecayminutes', tr('Автомобіль руйнується просто неба, хвилин'), 864, undefined, 1),
    bool('vehicle.vehiclesdroploot', tr('Зі знищеного транспорту випадають речі'), true),
  ] },
  { title: tr('Карта гравця'), items: [
    bool('server.mapenabled', tr('Карта в грі'), true), bool('server.compassenabled', tr('Компас'), true),
    bool('server.hideplayeronmap', tr('Не показувати гравцеві, де він'), false),
    bool('server.fogofwar', tr('Туман на невідомій місцевості'), false),
    int('server.maximummapmarkers', tr('Позначок на гравця'), 5),
  ] },
  { title: tr('Турелі та промисловість'), items: [
    num('sentry.interferenceradius', tr('Радіус перешкод турелей, метрів'), 40), int('sentry.maxinterference', tr('Турелей у цьому радіусі'), 12),
    num('server.conveyormovefrequency', tr('Конвеєр працює кожні, секунд'), 5, tr('0 вимикає')),
    num('server.industrialcrafterfrequency', tr('Автокрафтер працює кожні, секунд'), 5, tr('0 вимикає')),
  ] },
  { title: tr('Підключення і журнал'), items: [
    num('server.rejoin_delay', tr('Повторний вхід через, секунд'), 300), int('server.maxconnectionsperip', tr('Підключень з однієї IP-адреси'), 5, undefined, 1),
    int('server.savebackupcount', tr('Резервних копій світу'), 2),
    bool('server.censorplayerlist', tr('Приховувати імена гравців у Steam'), true),
    bool('server.printreportstoconsole', tr('Скарги гравців (F7) у консолі'), false),
    bool('chat.serverlog', tr('Чат у журналі сервера'), true),
  ] },
];

/** Рівень «Профі»: параметр гри з cvars.json, тип визначає типове значення. Опис без перекладу лишається англійським. */
export const fromGame = ([key, def, text], translated = {}) => ({
  key, label: key, def, hint: translated[text] ?? text, original: translated[text] && text,
  type: def === 'true' || def === 'false' ? 'bool' : /^-?\d+(\.\d+)?(e[+-]?\d+)?$/i.test(def) ? 'num' : 'text',
});

/** Перелік параметрів гри. Переклад необовʼязковий: файл cvars.<мова>.json, ключ у ньому: англійський опис. */
export async function loadGame(lang) {
  const [list, translated] = await Promise.all([
    fetch('cvars.json').then(r => r.json()),
    lang === 'en' ? {} : fetch(`cvars.${lang}.json`).then(r => r.ok ? r.json() : {}).catch(() => ({})),
  ]);
  return list.map(row => fromGame(row, translated));
}

/** На клавіатурі апостроф ', а в текстах ʼ. */
export const forSearch = text => text.toLowerCase().replace(/['’`]/g, 'ʼ');
/** Шукає за назвою, показаним описом і англійським. q уже після forSearch. */
export const matches = (item, q) => forSearch(`${item.key} ${item.hint} ${item.original ?? ''}`).includes(q);

export const KNOWN = new Set(GROUPS.flatMap(g => g.items.map(i => i.key)));

/** Панель передає ці параметри під час запуску, їхнє місце у «Налаштуваннях». */
export const MANAGED = new Set(['server.ip', 'server.port', 'server.queryport', 'server.identity', 'server.hostname', 'server.description',
  'server.level', 'server.seed', 'server.worldsize', 'server.maxplayers', 'server.saveinterval',
  'rcon.ip', 'rcon.port', 'rcon.password', 'rcon.web', 'app.port']);

export const NAME = /^[a-z_]\w*(\.\w+)+$/i;
export const isOn = v => ['true', 'yes', '1'].includes(v.toLowerCase());
export const isBool = v => ['true', 'false'].includes(v.toLowerCase());

/** Рядки файлу. name є лише в рядків із параметром, коментарі та решта лишаються недоторканими. */
export function parse(source) {
  const lines = source.split(/\r?\n/);
  if (lines.at(-1) === '') lines.pop();
  return lines.map(line);
}
function line(raw) {
  const m = raw.match(/^\s*([a-z_]\w*(?:\.\w+)+)(?:\s+(.*?))?\s*$/i);
  if (!m) return { text: raw };
  const rest = m[2] ?? '';
  // Rust бере перше слово або текст у лапках.
  const v = rest.match(/^"([^"]*)"|^(\S*)/);
  const value = v[1] ?? v[2];
  // Команду з кількома аргументами (oxide.grant …) не можна звести до одного значення.
  return { text: raw, name: m[1].toLowerCase(), value, single: /^\s*(\/\/|#|$)/.test(rest.slice(v[0].length)) };
}
export const stringify = lines => lines.map(l => l.text + '\r\n').join('');

/** Діє останній рядок із цим параметром. */
export const get = (lines, key) => lines.findLast(l => l.name === key)?.value;

export function set(lines, key, value) {
  const last = lines.findLast(l => l.name === key);
  const fresh = line(`${key} ${/^[\w.-]+$/.test(value) ? value : `"${value}"`}`);
  if (!last) return [...lines, fresh];
  return lines.filter(l => l.name !== key || l === last).map(l => l === last ? fresh : l);
}
