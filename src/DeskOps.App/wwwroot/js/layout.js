// Window layouts: a drawing of the screens to scale in which windows are moved with mouse or keyboard.
import { app, button, call, check, dialog, h, iconButton, input, labelled, newId, select, t, toast } from './core.js';
import { session, touch, reshape, save } from './workspace.js';
import { runNow } from './main.js';

export const makeLayout = () => ({ id: newId(), name: '', screens: [], windows: [] });
const PLACES = { full: [0, 0, 1, 1], leftHalf: [0, 0, .5, 1], rightHalf: [.5, 0, .5, 1], topHalf: [0, 0, 1, .5], bottomHalf: [0, .5, 1, .5], leftThird: [0, 0, 1 / 3, 1], middleThird: [1 / 3, 0, 1 / 3, 1], rightThird: [2 / 3, 0, 1 / 3, 1], topLeft: [0, 0, .5, .5], topRight: [.5, 0, .5, .5], bottomLeft: [0, .5, .5, .5], bottomRight: [.5, .5, .5, .5] };
const near = (a, b) => Math.abs(a - b) < .004;
const placeOf = w => Object.keys(PLACES).find(k => PLACES[k].every((v, i) => near(v, [w.x, w.y, w.w, w.h][i]))) ?? '';
const clamp = (v, min, max) => Math.min(Math.max(v, min), max);
const round = v => Math.round(v * 1e4) / 1e4;
const label = w => w.app.replace(/\.exe$/i, '');

/** Lets the user pick from the windows that are open now. Titles are shown but not stored. */
async function capture(l) {
  const now = await call('windows.capture');
  const chosen = new Set(now.windows.filter(w => w.place.state !== 'minimized'));
  const ok = await dialog(t('layout.capture'), now.windows.length === 0 ? h('p', {}, t('layout.noWindows')) : [h('p', {}, t('layout.captureText')), h('div', { class: 'choices checks' }, now.windows.map(w => check(`${w.title} (${label(w.place)})`, chosen.has(w), on => on ? chosen.add(w) : chosen.delete(w))))],
    now.windows.length === 0 ? [[t('ui.close'), null]] : [[t('ui.cancel'), null], [t('layout.take'), true, 'primary']], { wide: true });
  if (!ok) return;
  l.screens = now.screens;
  l.windows = now.windows.filter(w => chosen.has(w)).map(w => ({ ...w.place }));
  reshape();
}

function stage(l) {
  const all = l.screens.map(s => s.bounds), left = Math.min(...all.map(b => b.x)), top = Math.min(...all.map(b => b.y));
  const width = Math.max(...all.map(b => b.x + b.w)) - left, height = Math.max(...all.map(b => b.y + b.h)) - top;
  const pct = (v, of) => `${v / of * 100}%`;
  const el = h('div', { class: 'stage', style: { 'aspect-ratio': `${width} / ${height}`, 'max-width': `${Math.round(380 * width / height)}px` } }, l.screens.map((s, i) => h('div', { class: 'screen', style: { left: pct(s.bounds.x - left, width), top: pct(s.bounds.y - top, height), width: pct(s.bounds.w, width), height: pct(s.bounds.h, height) } }, h('span', {}, t('layout.screen', { n: i + 1 })))));
  l.windows.forEach((w, i) => {
    const area = l.screens[w.screen].work;
    const box = h('div', { class: `win ${w.state}`, role: 'button', tabindex: 0, 'aria-label': `${label(w)}: ${t('layout.keys')}`, title: label(w) }, h('span', {}, label(w)), h('i', { class: 'grip' }));
    const put = () => { for (const [k, v] of [['left', pct(area.x - left + w.x * area.w, width)], ['top', pct(area.y - top + w.y * area.h, height)], ['width', pct(w.w * area.w, width)], ['height', pct(w.h * area.h, height)]]) box.style.setProperty(k, v); };
    put();
    const limit = () => { w.w = clamp(w.w, .1, 1); w.h = clamp(w.h, .1, 1); w.x = clamp(w.x, 0, 1 - w.w); w.y = clamp(w.y, 0, 1 - w.h); for (const k of ['x', 'y', 'w', 'h']) w[k] = round(w[k]); };
    box.addEventListener('pointerdown', e => {
      const start = [e.clientX, e.clientY], old = { ...w }, resize = e.target.classList.contains('grip'), scale = width / el.clientWidth;
      const snap = v => Math.round(v * 24) / 24;
      box.setPointerCapture(e.pointerId);
      let moved = false;
      const move = m => {
        const dx = (m.clientX - start[0]) * scale / area.w, dy = (m.clientY - start[1]) * scale / area.h;
        if (!moved && Math.hypot(m.clientX - start[0], m.clientY - start[1]) < 4) return;
        moved = true;
        if (resize) { w.w = snap(old.x + old.w + dx) - w.x; w.h = snap(old.y + old.h + dy) - w.y; } else { w.x = snap(old.x + dx); w.y = snap(old.y + dy); }
        w.state = 'normal';
        limit(); put();
      };
      const up = () => { box.removeEventListener('pointermove', move); if (moved) reshape(); };
      box.addEventListener('pointermove', move);
      box.addEventListener('pointerup', up, { once: true });
      box.addEventListener('pointercancel', up, { once: true });
    });
    box.addEventListener('keydown', e => {
      const d = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] }[e.key];
      if (!d) return;
      e.preventDefault();
      if (e.shiftKey) { w.w += d[0] / 24; w.h += d[1] / 24; } else { w.x += d[0] / 24; w.y += d[1] / 24; }
      w.state = 'normal';
      limit(); reshape();
      document.querySelectorAll('.win')[i].focus();
    });
    el.append(box);
  });
  return el;
}

export function layoutForm(l) {
  const add = async () => {
    if (!l.screens.length) l.screens = await call('windows.screens');
    l.windows.push({ app: '', titleContains: '', screen: 0, x: 0, y: 0, w: .5, h: 1, state: 'normal' });
    reshape();
  };
  const percent = (w, key, name) => labelled(name, input(Math.round(w[key] * 1000) / 10, v => { w[key] = round(v / 100); touch(); }, { type: 'number', min: key === 'w' || key === 'h' ? '1' : '-100', max: '100', step: '0.1', onchange: reshape }), '', 'tiny');
  return [
    h('p', { class: 'row' }, button(t('layout.capture'), () => capture(l), { symbol: 'camera', kind: l.windows.length ? '' : 'primary' }), button(t('layout.add'), add, { symbol: 'plus' })),
    l.windows.length === 0 ? h('p', { class: 'quiet' }, t('layout.empty')) : [stage(l), h('p', { class: 'hint' }, t('layout.stageHint'))],
    h('ol', { class: 'cards compact' }, l.windows.map((w, i) => h('li', {}, h('div', { class: 'fields' },
      labelled(t('layout.app'), input(w.app, set(w, 'app'), { placeholder: 'notepad.exe' })),
      labelled(t('layout.titleContains'), input(w.titleContains, set(w, 'titleContains'), { placeholder: t('rule.any') })),
      l.screens.length > 1 && labelled(t('layout.on'), select(String(w.screen), l.screens.map((_, n) => [String(n), t('layout.screen', { n: n + 1 })]), v => { w.screen = Number(v); reshape(); }), '', 'short'),
      labelled(t('layout.place'), select(placeOf(w), [['', t('layout.own')], ...Object.keys(PLACES).map(k => [k, t(`place.${k}`)])], v => { if (v) { [w.x, w.y, w.w, w.h] = PLACES[v].map(round); reshape(); } }), '', 'short'),
      labelled(t('layout.state'), select(w.state, ['normal', 'maximized', 'minimized'].map(s => [s, t(`state.${s}`)]), v => { w.state = v; reshape(); }), '', 'short'),
      percent(w, 'x', t('layout.x')), percent(w, 'y', t('layout.y')), percent(w, 'w', t('layout.w')), percent(w, 'h', t('layout.h')),
      iconButton('trash', t('ui.remove', { name: label(w) }), () => { l.windows.splice(i, 1); reshape(); }))))),
    l.windows.length > 0 && h('p', { class: 'row foot' }, button(t('run.layout'), async () => { if (session.dirty) await save(); await runNow({ kind: 'layout', value: l.id })(); }, { symbol: 'run', kind: 'primary' }),
      app.data.canRestore && button(t('layout.restore'), async () => { await call('windows.restore'); toast(t('layout.restored')); }, { symbol: 'undo' })),
  ];
}
const set = (object, key) => value => { object[key] = value; touch(); };
