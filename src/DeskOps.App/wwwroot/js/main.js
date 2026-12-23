// Navigation and the screens around the editors: desk, history, settings.
import { app, applyTheme, button, call, caps, confirmBox, dialog, guard, h, icon, iconButton, loadLanguage, number, on, say, select, soon, t, toast, when, labelled, check } from './core.js';
import { actionText, itemsOf, EDITORS } from './editors.js';
import { renderList, renderEditor, leave, session } from './workspace.js';

const SCREENS = [['desk', 'desk'], ['profile', 'profile'], ['shortcut', 'shortcut'], ['rule', 'rule'], ['schedule', 'schedule'], ['layout', 'layout'], ['history', 'history'], ['settings', 'settings']];
const view = document.getElementById('view');
let screen = 'desk';
let runs = [], openRun = null;

export async function go(name, id = null) {
  if (!await leave()) return;
  session.kind = EDITORS[name] ? name : null;
  session.id = id;
  screen = name;
  if (name === 'history') runs = await call('runs');
  draw();
  view.focus();
}

function drawNav() {
  const d = app.data;
  document.getElementById('nav').replaceChildren(
    h('div', { class: 'brand' }, h('img', { src: 'logo.svg', alt: '', width: 30, height: 30 }), h('span', {}, 'DeskOps')),
    h('ul', {}, SCREENS.map(([name, symbol]) => h('li', {}, h('button', { type: 'button', 'aria-current': name === screen ? 'page' : null, onclick: guard(() => go(name)) }, icon(symbol), h('span', {}, t(`nav.${name}`)),
      EDITORS[name] && itemsOf(name).length > 0 && h('span', { class: 'count' }, number(itemsOf(name).length)))))),
    button(t(d.paused ? 'pause.resume' : 'pause.pause'), () => call('pause', { on: !d.paused }), { symbol: d.paused ? 'run' : 'pause', kind: d.paused ? 'marked' : 'on-nav', title: t('pause.hint') }));
}

/** Drawing the same place again keeps the scroll positions; otherwise saving would jump away from a preview. */
let drawn = null;
export function draw() {
  const place = `${screen}/${session.id}`, scrollers = () => [...document.querySelectorAll('#view,.list ul,.editor,.preview .table')];
  const tops = place === drawn ? scrollers().map(e => e.scrollTop) : [];
  drawn = place;
  drawNav();
  view.className = EDITORS[screen] ? 'split' : 'page';
  view.replaceChildren(...EDITORS[screen] ? [renderList(), renderEditor()] : ({ desk, history, settings })[screen]());
  scrollers().forEach((e, i) => { e.scrollTop = tops[i] ?? 0; });
}

// ---- desk ----------------------------------------------------------------------------------------

function problems() {
  const d = app.data, list = [];
  if (d.paused) list.push([t('problem.paused'), null]);
  for (const id of d.refusedKeys) { const s = d.shortcuts.find(s => s.id === id); if (s) list.push([t('problem.refused', { name: s.name, keys: s.keys }), () => go('shortcut', id)]); }
  const users = [...d.shortcuts, ...d.schedules.map(s => s.item)].filter(x => x.enabled && x.action.kind === 'rule');
  for (const r of d.rules) if (!r.allowed && users.some(u => u.action.value === r.item.id)) list.push([t('problem.notAllowed', { name: r.item.name }), () => go('rule', r.item.id)]);
  return list.map(([text, open]) => h('div', { class: 'notice' }, h('p', {}, text), open && button(t('ui.show'), open)));
}

export const runNow = action => async () => {
  const run = await call('run', action);
  if (run) report(run);
};
function report(run) {
  const bad = run.steps.filter(s => s.status === 'failed');
  toast(run.steps.length === 0 ? t('run.nothing', { name: run.name }) : bad.length ? `${t('run.problems', { name: run.name })} ${say(bad[0].detail)}` : t('run.done', { name: run.name }), bad.length > 0);
}

function desk() {
  const d = app.data;
  const keys = d.shortcuts.filter(s => s.enabled);
  const next = d.schedules.filter(s => s.item.enabled && s.next).sort((a, b) => a.next < b.next ? -1 : 1).slice(0, 6);
  if (!d.profiles.length && !d.rules.length && !d.layouts.length && !d.shortcuts.length && !d.schedules.length) return [
    h('h1', {}, t('welcome.title')), h('p', { class: 'lead' }, t('welcome.text')),
    h('div', { class: 'starts' }, ['profile', 'rule', 'layout'].map(k => h('button', { type: 'button', class: 'start', onclick: guard(async () => { await go(k, 'new'); }) }, icon(k), h('strong', {}, t(`welcome.${k}`)), h('span', {}, t(`welcome.${k}Text`))))),
    h('p', { class: 'row' }, button(t('welcome.examples'), async () => { const n = await call('examples', { language: app.language }); toast(t('welcome.added', { n })); }, { symbol: 'plus' }), h('span', { class: 'hint' }, t('welcome.examplesText'))),
  ];
  return [
    h('h1', {}, t('nav.desk')), ...problems(),
    h('section', { class: 'plate', 'aria-label': t('desk.keys') }, keys.length
      ? keys.map(s => h('button', { type: 'button', class: 'plate-key', onclick: guard(runNow(s.action)), disabled: s.action.kind === 'window', title: actionText(s.action) }, caps(s.keys), h('span', {}, s.name)))
      : h('p', {}, t('desk.noKeys'), ' ', button(t('new.shortcut'), () => go('shortcut', 'new')))),
    h('div', { class: 'columns' },
      h('section', {}, h('h2', {}, t('desk.start')), d.profiles.length + d.layouts.length === 0 && h('p', { class: 'quiet' }, t('desk.noProfiles')),
        h('ul', { class: 'rows' }, [...d.profiles.map(p => ['profile', p, t('profile.count', { n: p.items.length })]), ...d.layouts.map(l => ['layout', l, t('layout.count', { n: l.windows.length })])].map(([kind, x, info]) =>
          h('li', {}, icon(kind), h('button', { type: 'button', class: 'link', onclick: guard(() => go(kind, x.id)) }, x.name), h('span', { class: 'quiet' }, info),
            d.active.includes(`${kind}:${x.id}`) ? button(t('ui.stop'), () => call('stop')) : button(t(`run.${kind}`), runNow({ kind, value: x.id }), { symbol: 'run' }))))),
      h('section', {}, h('h2', {}, t('desk.next')), next.length === 0 && h('p', { class: 'quiet' }, t('desk.noNext')),
        h('ol', { class: 'line' }, next.map(s => h('li', {}, h('time', { datetime: s.next }, soon(s.next)), h('button', { type: 'button', class: 'link', onclick: guard(() => go('schedule', s.item.id)) }, s.item.name), h('span', { class: 'quiet' }, actionText(s.item.action))))),
        h('h2', {}, t('desk.recent')), d.recent.length === 0 && h('p', { class: 'quiet' }, t('desk.noRecent')),
        h('ul', { class: 'rows' }, d.recent.slice(0, 5).map(r => h('li', {}, status(r.status), h('button', { type: 'button', class: 'link', onclick: guard(async () => { openRun = r.id; await go('history'); }) }, r.name), h('time', { class: 'quiet', datetime: r.started }, soon(r.started))))))),
  ];
}
const status = s => h('span', { class: `status ${s}` }, t(`status.${s}`));

// ---- history -------------------------------------------------------------------------------------

function history() {
  const run = runs.find(r => r.id === openRun);
  return [
    h('div', { class: 'head' }, h('h1', {}, t('nav.history')), runs.length > 0 && button(t('history.clear'), async () => {
      if (await confirmBox(t('history.clear'), t('history.clearText'), t('history.clear'))) await call('runs.clear');
    }, { symbol: 'trash' })),
    runs.length === 0 ? h('p', { class: 'lead' }, t('history.empty')) : h('div', { class: 'history' },
      h('ul', { class: 'run-list' }, runs.map(r => h('li', {}, h('button', { type: 'button', 'aria-expanded': String(r.id === openRun), onclick: () => { openRun = r.id === openRun ? null : r.id; draw(); } },
        status(r.status), h('strong', {}, r.name), h('span', { class: 'quiet' }, `${t(`kind.${r.kind}`)}, ${t(`trigger.${r.trigger}`)}`), h('time', { class: 'quiet', datetime: r.started }, when(r.started)))))),
      run ? h('section', { class: 'run', 'aria-label': run.name }, h('div', { class: 'head' }, h('h2', {}, run.name), run.canUndo && button(t('history.undo'), async () => {
        if (!await confirmBox(t('history.undo'), t('history.undoText'), t('history.undo'), 'primary')) return;
        const undo = await call('run.undo', { id: run.id });
        openRun = undo.id; runs = await call('runs'); draw(); report(undo);
      }, { symbol: 'undo', kind: 'primary' })), steps(run.steps)) : h('p', { class: 'quiet run' }, t('history.choose'))),
  ];
}
export function steps(list) {
  if (list.length === 0) return h('p', { class: 'quiet' }, t('history.nothing'));
  return h('div', {}, h('ul', { class: 'steps' }, list.slice(0, 300).map(s => h('li', {}, status(s.status), h('div', {}, h('p', { class: 'path' }, s.subject), s.detail && h('p', { class: 'quiet path' }, say(s.detail)))))),
    list.length > 300 && h('p', { class: 'quiet' }, t('ui.more', { n: number(list.length - 300) })));
}

// ---- settings ------------------------------------------------------------------------------------

function settings() {
  const d = app.data;
  const set = async (key, value) => { await call('settings.set', { key, value }); await refresh(); };
  return [
    h('h1', {}, t('nav.settings')),
    h('div', { class: 'settings' },
      labelled(t('settings.language'), select(d.settings.language, [['en', 'English'], ['tr', 'Türkçe'], ['auto', t('settings.auto')]], guard(v => set('language', v)))),
      labelled(t('settings.theme'), select(d.settings.theme, [['auto', t('settings.auto')], ['light', t('settings.light')], ['dark', t('settings.dark')]], guard(v => set('theme', v)))),
      check(t('settings.tray'), d.settings.closeToTray === 'true', guard(v => set('closeToTray', String(v)))), h('p', { class: 'hint' }, t('settings.trayText')),
      check(t('settings.autostart'), d.autostart, guard(v => call('autostart.set', { on: v }))), h('p', { class: 'hint' }, t('settings.autostartText')),
      h('h2', {}, t('settings.data')), h('p', {}, t('settings.dataText')), h('p', { class: 'path' }, d.dataFolder),
      h('p', { class: 'row' }, button(t('settings.open'), () => call('data.open'), { symbol: 'folder' }), button(t('settings.export'), async () => { if (await call('export')) toast(t('settings.exported')); }, { symbol: 'up' }), button(t('settings.import'), importFile, { symbol: 'down' })),
      h('h2', {}, t('settings.about')), h('p', {}, t('settings.aboutText', { version: d.version }))),
  ];
}

async function importFile() {
  const found = await call('import.read');
  if (!found) return;
  const yes = await dialog(t('import.title', { n: found.length }), h('div', {}, h('p', {}, t('import.text')),
    h('ul', { class: 'steps' }, found.map(i => h('li', {}, h('span', { class: 'status' }, t(`kind.${i.kind}`)), h('div', {}, h('p', {}, i.name), i.details.map(x => h('p', { class: 'quiet path' }, x))))))),
  [[t('ui.cancel'), null], [t('import.yes'), true, 'primary']], { wide: true });
  if (yes) toast(t('welcome.added', { n: await call('import.confirm') }));
}

// ---- start ---------------------------------------------------------------------------------------

async function refresh() {
  const language = app.data?.settings.language;
  app.data = await call('state');
  if (app.data.settings.language !== language) await loadLanguage(app.data.settings.language);
  applyTheme(app.data.settings.theme);
  if (screen === 'history') runs = await call('runs');
  // Unsaved input is never drawn over.
  if (EDITORS[screen] && session.dirty) { drawNav(); view.firstElementChild.replaceWith(renderList()); return; }
  const all = () => [...document.querySelectorAll('button,input,select,summary')], at = all().indexOf(document.activeElement);
  draw();
  if (at >= 0) all()[at]?.focus({ preventScroll: true });
}
let waiting = false;
on('changed', () => { if (waiting) return; waiting = true; setTimeout(guard(async () => { waiting = false; await refresh(); }), 60); });
on('failed', ({ name }) => toast(t('run.failedLater', { name }), true));
on('problem', m => toast(say(m), true));
matchMedia('(prefers-color-scheme: dark)').addEventListener('change', () => applyTheme(app.data.settings.theme));
addEventListener('contextmenu', e => e.preventDefault());
session.redraw = draw;
session.go = go;
await refresh();
document.body.dataset.ready = '';
