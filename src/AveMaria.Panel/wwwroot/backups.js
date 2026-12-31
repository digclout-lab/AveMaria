import { tr } from './i18n.js';
import { card, h } from './ui.js';

/** Вкладка «Копії». */
export function drawBackups(s, body) { body.append(card(h('h3', {}, tr('Резервні копії')))); }
