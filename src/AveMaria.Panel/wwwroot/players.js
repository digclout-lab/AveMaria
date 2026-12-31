import { tr } from './i18n.js';
import { card, h } from './ui.js';

/** Вкладка «Гравці». */
export function drawPlayers(s, body) { body.append(card(h('h3', {}, tr('Гравці')))); }
