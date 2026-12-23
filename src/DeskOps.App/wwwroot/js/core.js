// Bridge to the program, translations and small DOM helpers.
const pending = new Map();
const listeners = new Map();
let nextId = 1;

window.chrome.webview.addEventListener('message', ({ data }) => {
  if (data.event) { for (const f of listeners.get(data.event) ?? []) f(data.data); return; }
  const p = pending.get(data.id);
  pending.delete(data.id);
  if (data.error) p?.reject(data.error); else p?.resolve(data.result);
});

export const call = (method, params = {}) => new Promise((resolve, reject) => {
  const id = nextId++;
  pending.set(id, { resolve, reject });
  window.chrome.webview.postMessage({ id, method, params });
});
export function on(name, f) { if (!listeners.has(name)) listeners.set(name, new Set()); listeners.get(name).add(f); }

/** Everything the program knows; replaced as a whole after each change. */
export const app = { language: 'en', data: null };
let texts = {};

export async function loadLanguage(setting) {
  app.language = setting === 'auto' ? (navigator.language.startsWith('tr') ? 'tr' : 'en') : setting;
  texts = await (await fetch(`i18n/${app.language}.json`)).json();
  document.documentElement.lang = app.language;
}
export function applyTheme(setting) {
  document.documentElement.dataset.theme = setting === 'auto' ? (matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light') : setting;
}

export const t = (key, args = {}) => (texts[key] ?? key).replace(/\{(\w+)\}/g, (m, n) => args[n] ?? m);

/** Turns a message from the program (key and values) into a sentence. */
export function say(message) {
  if (!message?.key) return String(message?.message ?? message);
  const args = { ...message.args };
  if (message.key === 'skip.missed') args.time = when(args.time);
  return t(message.key, args);
}

export const number = n => n.toLocaleString(app.language);
export const when = iso => new Date(iso).toLocaleString(app.language, { dateStyle: 'medium', timeStyle: 'short' });
/** "Today 09:00", "Tomorrow 09:00" or a date. */
export function soon(iso) {
  const d = new Date(iso), days = Math.round((new Date(d).setHours(0, 0, 0, 0) - new Date().setHours(0, 0, 0, 0)) / 864e5);
  const time = d.toLocaleTimeString(app.language, { hour: '2-digit', minute: '2-digit' });
  if (days === 0) return t('time.today', { time });
  if (days === 1) return t('time.tomorrow', { time });
  if (days === -1) return t('time.yesterday', { time });
  return when(iso);
}
export const size = b => b < 1024 ? `${b} B` : b < 1048576 ? `${number(Math.round(b / 1024))} KB` : `${number(Math.round(b / 104857.6) / 10)} MB`;

/** h('button', { class: 'x', onclick }, 'text', child) — text is always inserted as text. */
export function h(tag, props = {}, ...children) {
  const el = document.createElement(tag);
  for (const [k, v] of Object.entries(props)) {
    if (v === undefined || v === null || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'style') for (const [p, x] of Object.entries(v)) el.style.setProperty(p, x);
    else if (k in el && k !== 'list' && typeof v !== 'string') el[k] = v;
    else if (k === 'value') el.value = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  el.append(...children.flat(3).filter(c => c !== null && c !== undefined && c !== false));
  return el;
}

// Line symbols on a 20-unit grid, drawn for this app.
const ICONS = {
  desk: 'M3 4h8v12H3zM14 4h3v5h-3zM14 12h3v4h-3z', profile: 'M10 2.5v7M6 5.2a6.5 6.5 0 1 0 8 0', shortcut: 'M3.5 3h13v11l-1.5 3h-10l-1.5-3zM3.5 14h13M8 11l2-5 2 5M8.7 9.3h2.6',
  rule: 'M2.5 5.5h5l1.5 2h8.5V16h-15zM10 9.5v4M8 11.7l2 2 2-2', schedule: 'M10 5.5V10l3 2M10 3a7 7 0 1 0 .01 0', layout: 'M2.5 4h15v10h-15zM10 4v10M10 9h7.5M7 17h6', history: 'M4 5h12M4 10h12M4 15h7', settings: 'M3 6h8M15 6h2M3 14h2M9 14h8M13 4v4M7 12v4',
  run: 'M6 4l10 6-10 6z', plus: 'M10 4v12M4 10h12', trash: 'M4 6h12M8 6V3.5h4V6M5.5 6l1 11h7l1-11', close: 'M5 5l10 10M15 5L5 15', up: 'M10 16V4M5 9l5-5 5 5', down: 'M10 4v12M5 11l5 5 5-5', undo: 'M4 8h8a4 4 0 0 1 0 8H8M7 4.5L3.5 8 7 11.5',
  app: 'M3 4h14v12H3zM3 7.5h14', file: 'M5 2.5h7l3.5 3.5v11.5H5zM12 2.5V6h3.5', folder: 'M2.5 5h5l1.5 2h8.5v9h-15z', url: 'M10 3a7 7 0 1 0 .01 0M3 10h14M10 3c-4.5 4-4.5 10 0 14M10 3c4.5 4 4.5 10 0 14',
  eye: 'M2.5 10S5.5 5 10 5s7.5 5 7.5 5-3 5-7.5 5-7.5-5-7.5-5zM10 8a2 2 0 1 0 .01 0', pause: 'M7 4v12M13 4v12', camera: 'M3 6V3h3M17 6V3h-3M3 14v3h3M17 14v3h-3M7 7h6v6H7z',
};
export function icon(name) {
  const NS = 'http://www.w3.org/2000/svg', svg = document.createElementNS(NS, 'svg'), path = document.createElementNS(NS, 'path');
  svg.setAttribute('viewBox', '0 0 20 20'); svg.setAttribute('class', 'icon'); svg.setAttribute('aria-hidden', 'true');
  path.setAttribute('d', ICONS[name]);
  svg.append(path);
  return svg;
}

export function toast(text, bad = false) {
  const el = h('div', { class: `toast${bad ? ' bad' : ''}` }, h('span', {}, text), iconButton('close', t('ui.close'), () => el.remove()));
  document.getElementById('toasts').append(el);
  setTimeout(() => el.remove(), bad ? 12000 : 5000);
}
/** Runs an action and shows a failure instead of losing it. */
export const guard = f => async (...args) => { try { return await f(...args); } catch (e) { toast(say(e), true); if (!e.key) console.error(e); } };

export const button = (label, onclick, { kind = '', symbol, ...props } = {}) => h('button', { class: `btn ${kind}`, type: 'button', onclick: guard(onclick), ...props }, symbol && icon(symbol), h('span', {}, label));
export const iconButton = (symbol, label, onclick, props = {}) => h('button', { class: 'btn icon-only', type: 'button', 'aria-label': label, title: label, onclick: guard(onclick), ...props }, icon(symbol));

/** Modal dialog on the native element: focus is trapped and Esc cancels. Resolves with the chosen value. */
export function dialog(title, content, buttons, { wide = false } = {}) {
  return new Promise(resolve => {
    let answer = null;
    const finish = value => { answer = value; box.close(); };
    const box = h('dialog', { 'aria-labelledby': 'dlg-title', class: wide ? 'wide' : '' }, h('h2', { id: 'dlg-title' }, title), h('div', { class: 'dlg-body' }, typeof content === 'function' ? content(finish) : content),
      h('div', { class: 'dlg-buttons' }, buttons.map(([label, value, kind]) => button(label, () => finish(value), { kind }))));
    box.addEventListener('close', () => { box.remove(); resolve(answer); });
    document.body.append(box);
    box.showModal();
  });
}
export const confirmBox = (title, text, yes, kind = 'danger') => dialog(title, h('p', {}, text), [[t('ui.cancel'), null], [yes, true, kind]]);

export const select = (value, options, onchange, props = {}) => h('select', { onchange: e => onchange(e.target.value), ...props }, options.map(([v, l]) => h('option', { value: v, selected: v === value }, l)));
let labelId = 0;
/** Label above a control, connected for screen readers. The hint is read out with the field. */
export function labelled(label, control, hint, extra = '') {
  const target = control.matches('input,select,textarea') ? control : control.querySelector('input,select,textarea');
  target.id = `f${++labelId}`;
  if (hint) target.setAttribute('aria-describedby', `${target.id}h`);
  return h('div', { class: `field ${extra}` }, h('label', { for: target.id }, label), control, hint && h('p', { class: 'hint', id: `${target.id}h` }, hint));
}
export const input = (value, onchange, props = {}) => h('input', { type: 'text', value: String(value), spellcheck: 'false', autocomplete: 'off', oninput: e => onchange(props.type === 'number' ? Number(e.target.value) : e.target.value), ...props });
export const check = (label, checked, onchange, props = {}) => h('label', { class: 'check' }, h('input', { type: 'checkbox', checked, onchange: e => onchange(e.target.checked), ...props }), h('span', {}, label));

/** A combination drawn as key caps. */
export const caps = keys => h('span', { class: 'caps' }, (keys || '').split('+').filter(Boolean).map(k => h('kbd', {}, t(`key.${k}`) === `key.${k}` ? k : t(`key.${k}`))));
export const newId = () => crypto.randomUUID().replaceAll('-', '').slice(0, 12);
