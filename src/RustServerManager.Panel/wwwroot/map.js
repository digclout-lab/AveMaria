import { builderSection } from './map-builder.js';
import { customSection } from './map-custom.js';
import { previewSection } from './map-preview.js';
import { wipeSection } from './map-wipe.js';

/** Вкладка «Карта». Кожна частина повертає вузол або null. */
export function drawMap(s, body) {
  body.append(...[previewSection(s), wipeSection(s), builderSection(s), customSection(s)].filter(Boolean));
}
