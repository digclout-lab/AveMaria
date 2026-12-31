// Невеликі графіки без сторонніх бібліотек.
import { tr } from './i18n.js';
const NS = 'http://www.w3.org/2000/svg';
export function s(tag, attrs = {}, ...children) {
  const el = document.createElementNS(NS, tag);
  for (const [k, v] of Object.entries(attrs)) el.setAttribute(k, v);
  el.append(...children);
  return el;
}
const div = (cls, ...c) => { const d = document.createElement('div'); d.className = cls; d.append(...c); return d; };

const ICONS = {
  overview: 'M4 4h7v7H4zM13 4h7v7h-7zM4 13h7v7H4zM13 13h7v7h-7z', add: 'M12 5v14M5 12h14', exit: 'M10 4H5v16h5M14 8l4 4-4 4M18 12H9',
  server: 'M4 5h16v6H4zM4 13h16v6H4zM8 8h.01M8 16h.01', console: 'M4 5h16v14H4zM7 9l3 3-3 3M12 15h5', settings: 'M4 7h9M17 7h3M4 17h3M11 17h9M15 5v4M9 15v4',
  mods: 'M12 3l8 4.5v9L12 21l-8-4.5v-9zM4 7.5l8 4.5 8-4.5M12 12v9', plugins: 'M9 3v5M15 3v5M6 8h12v4a6 6 0 0 1-12 0zM12 18v3',
  players: 'M9 11a3.5 3.5 0 1 0 0-7 3.5 3.5 0 0 0 0 7zM3 20a6 6 0 0 1 12 0M16 4.5a3.5 3.5 0 0 1 0 6M17.5 14.5A6 6 0 0 1 21 20', map: 'M9 4L3 6.5v13L9 17l6 3 6-2.5v-13L15 7zM9 4v13M15 7v13',
  permissions: 'M8 15a4 4 0 1 0 0-8 4 4 0 0 0 0 8zM12 11h9M18 11v4', backups: 'M4 5h16v4H4zM6 9v10h12V9M10 13h4', automation: 'M12 21a8 8 0 1 0 0-16 8 8 0 0 0 0 16zM12 9v4l3 2M5 3L2 6M19 3l3 3', access: 'M6 11h12v9H6zM8.5 11V8a3.5 3.5 0 0 1 7 0v3',
  cfg: 'M6 3h8l4 4v14H6zM14 3v4h4M9 12h6M9 16h6',
  play: 'M8 5l11 7-11 7z', stop: 'M7 7h10v10H7z', restart: 'M19 12a7 7 0 1 1-2-5M19 4v4h-4', update: 'M12 4v11M7 11l5 5 5-5M5 20h14', upload: 'M12 16V5M7 9l5-5 5 5M5 20h14',
};
export const icon = name => s('svg', { class: 'icon', viewBox: '0 0 24 24', 'aria-hidden': 'true' }, s('path', { d: ICONS[name] }));

const W = 600, H = 150;
const path = (v, max, cap, w, h) => v.map((y, i) => `${i ? 'L' : 'M'}${(w * (cap - v.length + i) / (cap - 1)).toFixed(1)} ${(h - h * Math.min(y, max) / max).toFixed(1)}`).join('');

/** Графік з площею; update() міняє дані, не збиваючи наведення. */
export function areaChart({ max, unit, capacity, seconds, label }) {
  const line = s('path', { class: 'line' }), area = s('path', { class: 'area' });
  const svg = s('svg', { viewBox: `0 0 ${W} ${H}`, preserveAspectRatio: 'none', role: 'img' },
    s('defs', {}, s('linearGradient', { id: 'fade', x2: 0, y2: 1 }, s('stop', { 'stop-color': '#1fbf97', 'stop-opacity': .55 }), s('stop', { offset: 1, 'stop-color': '#0b5a63', 'stop-opacity': .05 }))),
    ...[0, .5, 1].map(f => s('line', { class: 'grid', x1: 0, x2: W, y1: H * f, y2: H * f })), area, line);
  const tip = document.createElement('span'), cross = div('cross', tip);
  cross.hidden = true;
  const el = div('chart', svg, cross);
  for (const f of [0, .5, 1]) { const y = div('y', `${max * (1 - f)}${unit}`); y.style.top = `${H * f}px`; el.append(y); }
  const x = div('x'); x.append(...[tr`${Math.round(capacity * seconds / 60)} хв тому`, tr('зараз')].map(t => { const e = document.createElement('span'); e.textContent = t; return e; }));
  el.append(x);
  let values = [], at = null;
  const hover = () => {
    const i = at === null ? -1 : Math.round(at * (capacity - 1)) - (capacity - values.length);
    cross.hidden = i < 0 || i >= values.length;
    if (cross.hidden) return;
    const ago = (values.length - 1 - i) * seconds;
    tip.textContent = `${Math.round(values[i])}${unit}, ${ago < 5 ? tr('зараз') : ago < 60 ? tr`${ago} с тому` : tr`${Math.round(ago / 60)} хв тому`}`;
    cross.style.left = `${44 + at * svg.clientWidth}px`;
    cross.classList.toggle('flip', at > .6);
  };
  el.addEventListener('pointermove', e => { const r = svg.getBoundingClientRect(); at = Math.max(0, Math.min(1, (e.clientX - r.left) / r.width)); hover(); });
  el.addEventListener('pointerleave', () => { at = null; hover(); });
  return { el, update(v) {
    values = v;
    const d = path(v, max, capacity, W, H);
    line.setAttribute('d', d);
    area.setAttribute('d', v.length > 1 ? `${d}L${W} ${H}L${(W * (capacity - v.length) / (capacity - 1)).toFixed(1)} ${H}Z` : '');
    svg.setAttribute('aria-label', tr`${label}: зараз ${Math.round(v.at(-1) ?? 0)}${unit}`);
    hover();
  } };
}

export const spark = (v, max, capacity) => s('svg', { class: 'spark', viewBox: '0 0 300 34', preserveAspectRatio: 'none', 'aria-hidden': 'true' },
  s('path', { class: 'line', d: path(v, max, capacity, 300, 32) }));

const level = p => p > 95 ? 'bad' : p > 85 ? 'warn' : '';
const COLORS = { '': '#2ff0a2', warn: '#f5b13d', bad: '#ff7087' };

export function gauge(percent, caption) {
  const p = Math.max(0, Math.min(100, percent)), R = 70, len = 2 * Math.PI * R, sweep = .75;
  const ring = (color, part, w) => s('circle', { cx: 100, cy: 100, r: R, fill: 'none', stroke: color, 'stroke-width': w, 'stroke-linecap': 'round', 'stroke-dasharray': `${len * sweep * part} ${len}`, transform: 'rotate(135 100 100)' });
  const ticks = Array.from({ length: 41 }, (_, i) => {
    const a = (135 + 270 * i / 40) * Math.PI / 180, on = i / 40 * 100 <= p && p > 0;
    return s('line', { x1: 100 + 84 * Math.cos(a), y1: 100 + 84 * Math.sin(a), x2: 100 + 93 * Math.cos(a), y2: 100 + 93 * Math.sin(a), stroke: on ? COLORS[level(p)] : '#1b2a31', 'stroke-width': 2.4, 'stroke-linecap': 'round' });
  });
  const b = document.createElement('b'); b.textContent = `${Math.round(p)}%`;
  const c = document.createElement('span'); c.className = 'small dim'; c.textContent = caption;
  return div('gauge', s('svg', { viewBox: '0 0 200 200', 'aria-hidden': 'true' }, ...ticks, ring('#101a20', 1, 7), ...(p > 0 ? [ring(COLORS[level(p)], p / 100, 7)] : [])), div('', b, c));
}

export function led(percent, count = 24) {
  const on = percent > 0 ? Math.max(1, Math.round(Math.min(100, percent) / 100 * count)) : 0;
  const el = div(`led ${level(percent)}`, ...Array.from({ length: count }, (_, i) => { const d = document.createElement('i'); if (i < on) d.className = 'on'; return d; }));
  el.setAttribute('aria-hidden', 'true');
  return el;
}

/** Частини: [{ value, color }]; решта кола лишається темною. */
export function donut(parts, total) {
  const R = 54, len = 2 * Math.PI * R;
  let start = 0;
  return s('svg', { viewBox: '0 0 140 140', 'aria-hidden': 'true' }, s('circle', { cx: 70, cy: 70, r: R, fill: 'none', stroke: '#111c22', 'stroke-width': 17 }),
    ...parts.map(p => {
      const size = len * p.value / total;
      const c = s('circle', { cx: 70, cy: 70, r: R, fill: 'none', stroke: `var(--c${p.color})`, 'stroke-width': 17, 'stroke-dasharray': `${Math.max(1, size - 3)} ${len}`, 'stroke-dashoffset': -start, transform: 'rotate(-90 70 70)' });
      start += size;
      return c;
    }));
}
