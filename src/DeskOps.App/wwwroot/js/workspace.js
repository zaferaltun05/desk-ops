// The list on the left and the editor on the right, shared by all five kinds of items.
import { app, button, call, confirmBox, dialog, h, icon, t, toast } from './core.js';
import { EDITORS, itemsOf } from './editors.js';

export const session = { kind: null, id: null, draft: null, dirty: false, extra: null, redraw: () => {}, go: () => {} };

const clone = x => JSON.parse(JSON.stringify(x));

/** Asks what to do with unsaved changes. Returns false when the user wants to stay. */
export async function leave() {
  if (session.dirty) {
    const answer = await dialog(t('unsaved.title', { name: session.draft.name || t('ui.unnamed') }), h('p', {}, t('unsaved.text')), [[t('unsaved.stay'), null], [t('unsaved.discard'), 'discard'], [t('ui.save'), 'save', 'primary']]);
    if (!answer) return false;
    if (answer === 'save') await save();
  }
  Object.assign(session, { draft: null, dirty: false, extra: null });
  return true;
}

export async function save() {
  const { kind, draft } = session;
  await call('item.save', { kind, item: draft });
  Object.assign(session, { id: draft.id, dirty: false });
  app.data = await call('state');
  session.redraw();
}

export function touch() {
  if (session.dirty) return;
  session.dirty = true;
  document.querySelector('.save-bar')?.classList.add('dirty');
  for (const b of document.querySelectorAll('.save-bar .needs-change')) b.disabled = false;
}
/** After a change that shows or hides fields. Keeps the focus where it was. */
export function reshape() {
  touch();
  const fields = '.editor input,.editor select,.editor button,.editor textarea', at = [...document.querySelectorAll(fields)].indexOf(document.activeElement);
  const top = document.querySelector('.editor').scrollTop;
  document.querySelector('.editor').replaceWith(renderEditor());
  document.querySelector('.editor').scrollTop = top;
  if (at >= 0) document.querySelectorAll(fields)[at]?.focus();
}

export function renderList() {
  const { kind } = session, list = itemsOf(kind);
  const row = (id, name, info, off) => h('li', {}, h('button', { type: 'button', class: off ? 'off' : '', 'aria-current': id === session.id ? 'true' : null, onclick: () => session.go(kind, id) }, h('strong', {}, name), h('span', { class: 'quiet' }, info)));
  return h('section', { class: 'list', 'aria-label': t(`nav.${kind}`) }, h('div', { class: 'head' }, h('h1', {}, t(`nav.${kind}`))),
    button(t(`new.${kind}`), () => session.go(kind, 'new'), { symbol: 'plus', kind: 'primary' }),
    h('ul', {}, list.map(x => row(x.id, x.name, EDITORS[kind].info(x), x.enabled === false))));
}

export function renderEditor() {
  const { kind } = session, editor = EDITORS[kind];
  if (!session.draft && session.id) {
    const found = itemsOf(kind).find(x => x.id === session.id);
    if (session.id === 'new') { session.draft = editor.make(); session.dirty = true; } else if (found) session.draft = clone(found);
  } else if (session.draft && !session.dirty) {
    const found = itemsOf(kind).find(x => x.id === session.draft.id);
    if (found) session.draft = clone(found); else Object.assign(session, { draft: null, id: null, extra: null });
  }
  const { draft } = session;
  if (!draft) return h('section', { class: 'editor empty' }, icon(kind), h('h2', {}, t(`${kind}.title`)), h('p', {}, t(`${kind}.about`)));
  const known = itemsOf(kind).some(x => x.id === draft.id);
  const el = h('form', { class: 'editor', novalidate: true, onsubmit: e => e.preventDefault() },
    h('div', { class: `save-bar${session.dirty ? ' dirty' : ''}` },
      h('input', { class: 'name', type: 'text', value: draft.name, maxlength: '80', placeholder: t('ui.namePlaceholder'), 'aria-label': t('ui.name'), spellcheck: 'false', oninput: e => { draft.name = e.target.value; touch(); } }),
      known && button(t('ui.delete'), remove, { symbol: 'trash' }),
      h('button', { type: 'button', class: 'btn needs-change', disabled: !session.dirty, onclick: () => { Object.assign(session, { draft: null, dirty: false, id: known ? draft.id : null }); session.redraw(); } }, t('ui.discard')),
      button(t('ui.save'), async () => { await save(); toast(t('ui.saved')); }, { kind: 'primary needs-change', disabled: !session.dirty })),
    editor.form(draft));
  el.addEventListener('keydown', e => { if (e.ctrlKey && e.key.toLowerCase() === 's') { e.preventDefault(); el.querySelector('.save-bar .primary').click(); } });
  return el;
}

async function remove() {
  const { kind, draft } = session;
  const users = [...app.data.shortcuts, ...app.data.schedules.map(s => s.item)].filter(x => x.action.kind === kind && x.action.value === draft.id).map(x => x.name);
  if (!await confirmBox(t('delete.title', { name: draft.name }), users.length ? t('delete.used', { names: users.join(', ') }) : t('delete.text'), t('ui.delete'))) return;
  await call('item.delete', { kind, id: draft.id });
  Object.assign(session, { draft: null, dirty: false, id: null, extra: null });
}
