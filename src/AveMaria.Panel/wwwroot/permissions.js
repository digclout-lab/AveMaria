import { tr } from './i18n.js';
import { card, h } from './ui.js';

/** Вкладка «Права» (лише з uMod). */
export function drawPermissions(s, body) { body.append(card(h('h3', {}, tr('Права')))); }
