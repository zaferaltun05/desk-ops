// The forms of profiles, shortcuts, file rules and schedules. The layout form lives in layout.js.
import { app, button, call, caps, check, dialog, h, icon, iconButton, input, labelled, newId, number, say, select, size, soon, t, toast } from './core.js';
import { session, touch, reshape, save } from './workspace.js';
import { layoutForm, makeLayout } from './layout.js';
import { runNow, steps } from './main.js';

export const itemsOf = kind => ({ profile: () => app.data.profiles, rule: () => app.data.rules.map(r => r.item), layout: () => app.data.layouts, shortcut: () => app.data.shortcuts, schedule: () => app.data.schedules.map(s => s.item) })[kind]();
const nameOf = (kind, id) => itemsOf(kind).find(x => x.id === id)?.name ?? t('action.missing');
export function actionText({ kind, value }) {
  if (kind === 'show') return t('action.show');
  if (kind === 'window') return t(`window.${value}`);
  return `${t(`action.${kind}`)}: ${kind === 'remind' ? value : nameOf(kind, value)}`;
}

const set = (object, key) => value => { object[key] = value; touch(); };
const setAnd = (object, key) => value => { object[key] = value; reshape(); };
/** Move up, move down, remove: buttons for lists whose order matters. */
const order = (list, i, name) => h('div', { class: 'order' },
  iconButton('up', t('ui.up', { name }), () => { [list[i - 1], list[i]] = [list[i], list[i - 1]]; reshape(); }, { disabled: i === 0 }),
  iconButton('down', t('ui.down', { name }), () => { [list[i + 1], list[i]] = [list[i], list[i + 1]]; reshape(); }, { disabled: i === list.length - 1 }),
  iconButton('trash', t('ui.remove', { name }), () => { list.splice(i, 1); reshape(); }));

// ---- profiles ------------------------------------------------------------------------------------

const pickInto = (kind, object, key) => async () => { const path = await call('pick', { kind }); if (path) { object[key] = path; reshape(); } };

async function chooseProgram(item) {
  const entries = await call('startMenu');
  const list = h('ul', { class: 'choices' });
  const chosen = await dialog(t('profile.startMenu'), finish => {
    const show = text => {
      const found = entries.filter(e => e.name.toLocaleLowerCase(app.language).includes(text.toLocaleLowerCase(app.language))).slice(0, 200);
      list.replaceChildren(...found.map(e => h('li', {}, h('button', { type: 'button', onclick: () => finish(e) }, e.name))), ...(found.length ? [] : [h('li', { class: 'quiet' }, t('profile.notFound'))]));
    };
    show('');
    return [labelled(t('ui.search'), input('', show, { autofocus: true })), list];
  }, [[t('ui.cancel'), null]]);
  if (chosen) { item.target = chosen.target; item.arguments = chosen.arguments; reshape(); }
}

function profileForm(p) {
  const add = kind => () => { p.items.push({ kind, target: '', arguments: '', workingFolder: '', delaySeconds: 0, skipIfRunning: true }); reshape(); };
  return [
    h('h2', {}, t('profile.items')),
    p.items.length === 0 && h('p', { class: 'quiet' }, t('profile.empty')),
    h('ol', { class: 'cards' }, p.items.map((x, i) => {
      const name = x.target.split(/[\\/]/).filter(Boolean).pop() || t(`item.${x.kind}`);
      return h('li', {}, h('div', { class: 'card-head' }, icon(x.kind), h('strong', {}, t(`item.${x.kind}`)), order(p.items, i, name)),
        labelled(t(`target.${x.kind}`), h('div', { class: 'with-button' }, input(x.target, set(x, 'target'), { placeholder: { app: 'notepad.exe', file: 'C:\\…', folder: '%USERPROFILE%\\Documents', url: 'https://' }[x.kind] }),
          x.kind === 'app' && button(t('profile.startMenu'), () => chooseProgram(x)), x.kind !== 'url' && button(t('ui.browse'), pickInto(x.kind, x, 'target')))),
        h('div', { class: 'fields' },
          x.kind === 'app' && labelled(t('profile.arguments'), input(x.arguments, set(x, 'arguments'))),
          x.kind === 'app' && labelled(t('profile.workingFolder'), input(x.workingFolder, set(x, 'workingFolder'), { placeholder: t('profile.sameFolder') })),
          labelled(t('profile.delay'), input(x.delaySeconds, set(x, 'delaySeconds'), { type: 'number', min: '0', max: '300' }), '', 'short')),
        x.kind === 'app' && check(t('profile.skip'), x.skipIfRunning, set(x, 'skipIfRunning')));
    })),
    h('p', { class: 'row' }, ['app', 'file', 'folder', 'url'].map(k => button(t(`add.${k}`), add(k), { symbol: k }))),
    h('h2', {}, t('profile.then')),
    labelled(t('profile.layout'), select(p.layout, [['', t('profile.noLayout')], ...app.data.layouts.map(l => [l.id, l.name])], set(p, 'layout')), t('profile.layoutHint')),
    h('p', { class: 'row foot' }, app.data.active.includes(`profile:${p.id}`) ? button(t('ui.stop'), () => call('stop')) : button(t('run.profile'), async () => { if (session.dirty) await save(); await runNow({ kind: 'profile', value: p.id })(); }, { symbol: 'run', kind: 'primary' })),
  ];
}

// ---- actions of shortcuts and schedules ----------------------------------------------------------

const WINDOW = ['leftHalf', 'rightHalf', 'topHalf', 'bottomHalf', 'leftThird', 'middleThird', 'rightThird', 'center', 'maximize', 'nextScreen'];
function actionFields(a, kinds) {
  const choices = kind => [['', t('action.choose')], ...itemsOf(kind).map(x => [x.id, x.name])];
  const first = kind => kind === 'window' ? 'leftHalf' : ['profile', 'rule', 'layout'].includes(kind) && itemsOf(kind).length === 1 ? itemsOf(kind)[0].id : '';
  const rule = a.kind === 'rule' && app.data.rules.find(r => r.item.id === a.value);
  return h('div', {}, h('div', { class: 'fields' },
    labelled(t('action.what'), select(a.kind, kinds.map(k => [k, t(`action.${k}`)]), v => { a.kind = v; a.value = first(v); reshape(); })),
    a.kind === 'window' ? labelled(t('action.activeWindow'), select(a.value, WINDOW.map(w => [w, t(`window.${w}`)]), set(a, 'value')))
      : a.kind === 'remind' ? labelled(t('action.text'), input(a.value, set(a, 'value')))
        : a.kind !== 'show' && labelled(t('action.which'), select(a.value, choices(a.kind), setAnd(a, 'value')))),
  rule && !rule.allowed && h('div', { class: 'notice' }, h('p', {}, t('problem.notAllowed', { name: rule.item.name })), button(t('ui.show'), () => session.go('rule', rule.item.id))));
}

// ---- shortcuts -----------------------------------------------------------------------------------

function keyName(e) {
  const k = e.keyCode;
  if ((k >= 65 && k <= 90) || (k >= 48 && k <= 57)) return String.fromCharCode(k);
  if (k >= 112 && k <= 135) return `F${k - 111}`;
  if (k >= 96 && k <= 105) return `Num${k - 96}`;
  return { 32: 'Space', 33: 'PageUp', 34: 'PageDown', 35: 'End', 36: 'Home', 37: 'Left', 38: 'Up', 39: 'Right', 40: 'Down', 45: 'Insert', 46: 'Delete' }[k];
}

function shortcutForm(s) {
  const note = h('p', { class: 'hint', role: 'status' }), shown = h('span', { class: 'big-caps' });
  const show = async () => {
    shown.replaceChildren(s.keys ? caps(s.keys) : t('keys.none'));
    note.textContent = app.data.refusedKeys.includes(s.id) && !session.dirty ? t('keys.refused') : t('keys.hint');
    if (!s.keys) return;
    try { const r = await call('keys.check', { keys: s.keys }); if (r.character) note.textContent = t('keys.types', { character: r.character }); } catch (e) { note.textContent = say(e); }
  };
  const record = h('button', { type: 'button', class: 'recorder' }, shown, h('span', {}, t('keys.press')));
  let recording = false;
  const stop = () => { if (!recording) return; recording = false; record.classList.remove('live'); record.lastChild.textContent = t('keys.press'); call('keys.recording', { on: false }).catch(() => {}); };
  record.addEventListener('click', async () => { if (recording) return stop(); recording = true; record.classList.add('live'); record.lastChild.textContent = t('keys.now'); await call('keys.recording', { on: true }); });
  record.addEventListener('blur', stop);
  record.addEventListener('keydown', e => {
    if (!recording) return;
    if (e.key === 'Tab') return;
    e.preventDefault(); e.stopPropagation();
    if (e.key === 'Escape') return stop();
    const key = keyName(e);
    if (!key || e.repeat) return;
    if (!e.ctrlKey && !e.altKey && !e.metaKey) { note.textContent = t('error.keysInvalid', { value: key }); return; }
    s.keys = [e.ctrlKey && 'Ctrl', e.altKey && 'Alt', e.shiftKey && 'Shift', e.metaKey && 'Win', key].filter(Boolean).join('+');
    touch(); stop(); show();
  });
  show();
  return [
    h('h2', {}, t('keys.title')), record, note,
    h('h2', {}, t('action.title')), actionFields(s.action, ['profile', 'layout', 'rule', 'window', 'show']),
    check(t('ui.enabled'), s.enabled, set(s, 'enabled')),
  ];
}

// ---- schedules -----------------------------------------------------------------------------------

const DAYS = ['monday', 'tuesday', 'wednesday', 'thursday', 'friday', 'saturday', 'sunday'];
const dayName = (day, style) => new Date(2024, 0, 1 + DAYS.indexOf(day)).toLocaleDateString(app.language, { weekday: style });
export function scheduleText(s) {
  if (s.kind === 'interval') return t('schedule.everyMinutes', { n: number(s.minutes) });
  if (s.kind === 'start') return t('schedule.start');
  if (s.kind === 'once') return `${s.date} ${s.time}`;
  return `${s.kind === 'daily' ? t('schedule.daily') : DAYS.filter(d => s.days.includes(d)).map(d => dayName(d, 'short')).join(', ')} ${s.time}`;
}

function scheduleForm(s) {
  const next = app.data.schedules.find(x => x.item.id === s.id)?.next;
  return [
    h('h2', {}, t('schedule.when')),
    h('div', { class: 'fields' },
      labelled(t('schedule.repeat'), select(s.kind, ['daily', 'weekly', 'interval', 'once', 'start'].map(k => [k, t(`schedule.${k}`)]), v => { s.kind = v; if (v === 'once' && !s.date) s.date = new Date(Date.now() + 864e5).toLocaleDateString('sv'); if (v === 'weekly' && !s.days.length) s.days = DAYS.slice(0, 5); reshape(); })),
      s.kind === 'once' && labelled(t('schedule.date'), input(s.date, set(s, 'date'), { type: 'date' }), '', 'short'),
      ['once', 'daily', 'weekly'].includes(s.kind) && labelled(t('schedule.time'), input(s.time, set(s, 'time'), { type: 'time' }), '', 'short'),
      s.kind === 'interval' && labelled(t('schedule.minutes'), input(s.minutes, set(s, 'minutes'), { type: 'number', min: '1', max: '10080' }), '', 'short')),
    s.kind === 'weekly' && h('fieldset', { class: 'days' }, h('legend', {}, t('schedule.days')), DAYS.map(d => check(dayName(d, 'long'), s.days.includes(d), on => { s.days = DAYS.filter(x => x === d ? on : s.days.includes(x)); touch(); }))),
    s.kind !== 'start' && check(t('schedule.catchUp'), s.catchUp, set(s, 'catchUp')),
    h('p', { class: 'hint' }, t('schedule.needsApp')),
    h('h2', {}, t('action.title')), actionFields(s.action, ['remind', 'profile', 'rule', 'layout']),
    check(t('ui.enabled'), s.enabled, set(s, 'enabled')),
    !session.dirty && s.enabled && s.kind !== 'start' && h('p', { class: 'next' }, next ? t('schedule.next', { time: soon(next) }) : t('schedule.over')),
  ];
}

// ---- file rules ----------------------------------------------------------------------------------

const TYPES = { images: '*.jpg;*.jpeg;*.png;*.gif;*.webp;*.heic', documents: '*.pdf;*.docx;*.doc;*.odt;*.txt;*.xlsx;*.pptx', audio: '*.mp3;*.wav;*.flac;*.m4a', video: '*.mp4;*.mkv;*.mov;*.avi', archives: '*.zip;*.7z;*.rar', installers: '*.exe;*.msi', all: '*' };

function ruleForm(r) {
  const shared = app.data.rules.find(x => x.item.id === r.id);
  const line = (l, i) => h('li', {},
    h('div', { class: 'card-head' }, icon('file'), h('strong', {}, t('rule.line', { n: i + 1 })), order(r.lines, i, t('rule.line', { n: i + 1 }))),
    h('div', { class: 'fields' },
      labelled(t('rule.pattern'), input(l.pattern, set(l, 'pattern')), t('rule.patternHint')),
      labelled(t('rule.type'), select(Object.keys(TYPES).find(k => TYPES[k] === l.pattern) ?? '', [['', t('rule.ownPattern')], ...Object.keys(TYPES).map(k => [k, t(`type.${k}`)])], v => { if (v) { l.pattern = TYPES[v]; reshape(); } }), '', 'short')),
    h('div', { class: 'fields' },
      labelled(t('rule.contains'), input(l.contains, set(l, 'contains'), { placeholder: t('rule.any') })),
      labelled(t('rule.older'), input(l.olderThanDays, set(l, 'olderThanDays'), { type: 'number', min: '0' }), '', 'short'),
      labelled(t('rule.larger'), input(l.largerThanMb, set(l, 'largerThanMb'), { type: 'number', min: '0' }), '', 'short')),
    h('div', { class: 'fields' },
      labelled(t('rule.action'), select(l.action, ['move', 'copy', 'rename', 'recycle'].map(a => [a, t(`do.${a}`)]), setAnd(l, 'action')), '', 'short'),
      ['move', 'copy'].includes(l.action) && labelled(t('rule.destination'), h('div', { class: 'with-button' }, input(l.destination, set(l, 'destination'), { placeholder: t('rule.destinationExample') }), button(t('ui.browse'), pickInto('folder', l, 'destination'))), t('rule.destinationHint'), 'wide'),
      l.action !== 'recycle' && labelled(t('rule.newName'), input(l.newName, set(l, 'newName'), { placeholder: l.action === 'rename' ? '{date} {name}' : t('rule.keepName') })),
      l.action !== 'recycle' && labelled(t('rule.exists'), select(l.ifExists, [['number', t('exists.number')], ['skip', t('exists.skip')]], set(l, 'ifExists')), '', 'short')));
  return [
    labelled(t('rule.folder'), h('div', { class: 'with-button' }, input(r.folder, set(r, 'folder'), { placeholder: '%USERPROFILE%\\Downloads' }), button(t('ui.browse'), pickInto('folder', r, 'folder')))),
    check(t('rule.subfolders'), r.subfolders, set(r, 'subfolders')),
    h('h2', {}, t('rule.lines')), h('p', { class: 'hint' }, t('rule.linesHint')),
    h('ol', { class: 'cards' }, r.lines.map(line)),
    button(t('rule.addLine'), () => { r.lines.push(makeLine()); reshape(); }, { symbol: 'plus' }),
    h('p', { class: 'row foot' }, button(t('rule.preview'), async () => {
      if (session.dirty) await save();
      session.extra = { plan: await call('rule.preview', { id: r.id }) };
      session.redraw();
      document.querySelector('.preview').scrollIntoView({ block: 'start' });
      document.querySelector('.preview h2').focus();
    }, { symbol: 'eye', kind: 'primary' }), h('span', { class: 'hint' }, t('rule.previewHint'))),
    preview(r, shared),
  ];
}

function preview(r, shared) {
  const { plan, result } = session.extra ?? {};
  if (result) return h('section', { class: 'preview result' }, h('h2', { tabindex: -1 }, t('preview.result')),
    h('p', { class: 'row' }, h('span', {}, t('preview.resultCount', { done: number(result.steps.filter(s => s.status === 'done').length), other: number(result.steps.filter(s => s.status !== 'done').length) })),
      button(t('history.undo'), async () => { const undo = await call('run.undo', { id: result.id }); session.extra = { result: { ...undo, undone: true } }; session.redraw(); toast(t('run.done', { name: undo.name })); }, { symbol: 'undo', disabled: result.undone || !result.steps.some(s => s.status === 'done') })), steps(result.steps));
  if (!plan || session.dirty || shared?.version !== plan.version) return null;
  const todo = plan.items.filter(i => !i.skip);
  const short = p => p.toLowerCase().startsWith(`${plan.folder.toLowerCase()}\\`) ? p.slice(plan.folder.length + 1) : p;
  return h('section', { class: 'preview' }, h('h2', { tabindex: -1 }, t('preview.title')),
    h('p', {}, todo.length ? t('preview.count', { n: number(todo.length), size: size(todo.reduce((a, i) => a + i.size, 0)) }) : t('preview.nothing'), ' ', plan.unmatched > 0 && t('preview.unmatched', { n: number(plan.unmatched) })),
    plan.items.length > 0 && h('div', { class: 'table' }, h('table', {}, h('thead', {}, h('tr', {}, h('th', {}, t('preview.file')), h('th', {}, t('preview.what')), h('th', {}, t('rule.lineShort')))),
      h('tbody', {}, plan.items.slice(0, 500).map(i => h('tr', { class: i.skip ? 'skip' : '' }, h('td', { class: 'path' }, short(i.from)), h('td', { class: 'path' }, i.skip ? say({ key: i.skip, args: { path: short(i.to) } }) : t(`will.${i.action}`, { path: short(i.to) })), h('td', {}, i.line + 1)))))),
    plan.items.length > 500 && h('p', { class: 'hint' }, t('ui.more', { n: number(plan.items.length - 500) })),
    h('p', { class: 'row' }, todo.length > 0 && button(t('preview.apply', { n: number(todo.length) }), async () => {
      session.extra = { result: await call('rule.apply', { plan: plan.id }) };
      app.data = await call('state');
      session.redraw();
    }, { kind: 'primary', symbol: 'run' }), button(t('preview.cancel'), () => { session.extra = null; session.redraw(); })),
    check(t('preview.allow'), shared.allowed, async on => { try { await call('rule.allow', { id: r.id, on, version: plan.version }); } catch (e) { toast(say(e), true); } }), h('p', { class: 'hint' }, t('preview.allowHint')));
}
const makeLine = () => ({ pattern: '*', contains: '', olderThanDays: 0, largerThanMb: 0, action: 'move', destination: '', newName: '', ifExists: 'number' });

export const EDITORS = {
  profile: { make: () => ({ id: newId(), name: '', items: [], layout: '' }), info: p => t('profile.count', { n: p.items.length }), form: profileForm },
  shortcut: { make: () => ({ id: newId(), name: '', keys: '', enabled: true, action: { kind: 'window', value: 'leftHalf' } }), info: s => caps(s.keys), form: shortcutForm },
  rule: { make: () => ({ id: newId(), name: '', folder: '', subfolders: false, lines: [{ ...makeLine(), pattern: TYPES.images }] }), info: r => r.folder.split(/[\\/]/).filter(Boolean).pop() ?? '', form: ruleForm },
  schedule: { make: () => ({ id: newId(), name: '', enabled: true, kind: 'daily', date: '', time: '09:00', days: [], minutes: 60, catchUp: true, action: { kind: 'remind', value: '' } }), info: scheduleText, form: scheduleForm },
  layout: { make: makeLayout, info: l => t('layout.count', { n: l.windows.length }), form: layoutForm },
};
