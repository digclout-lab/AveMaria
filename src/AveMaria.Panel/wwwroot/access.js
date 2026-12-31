import { tr } from './i18n.js';
import { card, h } from './ui.js';

/** Сторінка «Доступ»: користувачі, ролі, вхід з інших пристроїв. */
export function drawAccess(body) { body.append(h('h2', {}, tr('Доступ'))); }
