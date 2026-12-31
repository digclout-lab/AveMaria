import { tr } from './i18n.js';
import { autostartSection } from './autostart.js';
import { autoUpdateSection } from './autoupdate.js';
import { discordSection } from './discord.js';
import { scheduleCard } from './schedule.js';

/** Вкладка «Автоматика». Кожна частина повертає вузол або null. */
export function drawAutomation(s, body) {
  body.append(...[
    scheduleCard(s, 'restart', {
      title: tr('Перезапуски за розкладом'),
      hint: tr('Перед перезапуском сервер збереже світ. Якщо сервер зупинено, перезапуск пропускається.'),
      warn: tr('Сервер перезапуститься через {0} хв.'),
    }),
    autoUpdateSection(s), autostartSection(s), discordSection(s),
  ].filter(Boolean));
}
