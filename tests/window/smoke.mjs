// Uses the real window like a person: node tests/window/smoke.mjs [path to DeskOps.exe] [--shots]
// Works in its own temporary folder; the user's data, files and windows are not touched.
import assert from 'node:assert/strict';
import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync, mkdtempSync, readdirSync, rmSync, utimesSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { fileURLToPath } from 'node:url';
import { launch, sleep } from './cdp.mjs';

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '../..');
const args = process.argv.slice(2);
const exe = path.resolve(args.find(a => !a.startsWith('--')) ?? path.join(root, 'src/DeskOps.App/bin/Debug/net10.0-windows/DeskOps.exe'));
const shots = args.includes('--shots') ? path.join(root, 'docs/screenshots') : null;
const work = mkdtempSync(path.join(tmpdir(), 'deskops-ui-'));
const data = path.join(work, 'data'), demo = path.join(work, 'Downloads');
let count = 0, page, helper;
const ok = name => { count++; console.log(`ok   ${name}`); };
const tree = () => readdirSync(demo, { recursive: true, withFileTypes: true }).filter(e => e.isFile()).map(e => path.relative(demo, path.join(e.parentPath, e.name)).replaceAll('\\', '/')).sort();
const wait = async (what, f) => { for (let i = 0; i < 160; i++) { if (await f()) return; await sleep(50); } throw new Error(`Timed out: ${what}`); };
const ready = "document.body.dataset.ready!==undefined";
const set = (key, value) => page.eval(`const c=await import('./js/core.js');await c.call('settings.set',{key:'${key}',value:'${value}'})`);
const choose = (label, value) => page.eval(`const l=[...document.querySelectorAll('label')].find(l=>l.textContent===${JSON.stringify(label)}),s=document.getElementById(l.htmlFor),o=[...s.options].find(o=>o.text===${JSON.stringify(value)});if(!o)throw new Error('no option ${value}');s.value=o.value;s.dispatchEvent(new Event('change'))`);
const name = async text => { await page.eval("const e=document.querySelector('.save-bar .name');e.focus();e.select()"); await page.send('Input.insertText', { text }); };
const save = async () => { await page.click('.save-bar button', 'Save'); await page.until("document.querySelector('.save-bar .primary').disabled", 'saved'); };
// Pictures are published: the temporary folder, which contains the account name, is shown as C:\Demo.
const hide = () => page.eval(`const m=s=>s.replaceAll(${JSON.stringify(work)},'C:\\\\Demo');const w=document.createTreeWalker(document.body,NodeFilter.SHOW_TEXT);while(w.nextNode())if(m(w.currentNode.data)!==w.currentNode.data)w.currentNode.data=m(w.currentNode.data);for(const i of document.querySelectorAll('input'))if(m(i.value)!==i.value)i.value=m(i.value);for(const t of document.querySelectorAll('.toast'))t.remove()`);
const private_ = () => page.eval(`return [document.body.textContent,...[...document.querySelectorAll('input')].map(i=>i.value)].some(s=>/[\\\\/]Users[\\\\/]/i.test(s))`);
/** A redraw between hiding and taking the picture would bring the real path back, so it is checked afterwards. */
const shot = async file => {
  if (!shots) return;
  await sleep(300);
  for (let i = 0; i < 5; i++) {
    await hide(); await page.shot(path.join(shots, `${file}.png`));
    if (!await private_()) return;
  }
  rmSync(path.join(shots, `${file}.png`)); throw new Error(`Private path in ${file}`);
};
const ps = script => spawnSync('powershell.exe', ['-NoProfile', '-Command', script], { encoding: 'utf8' }).stdout.trim();

mkdirSync(demo);
for (const [f, y, n] of [['holiday beach.jpg', 2025, 90000], ['product photo.png', 2026, 48000], ['invoice 0412.pdf', 2026, 21000], ['meeting notes.docx', 2026, 15000], ['price list.xlsx', 2026, 9000], ['old project.zip', 2024, 400000], ['film.mp4.crdownload', 2026, 5000], ['keys.asc', 2026, 900]]) {
  writeFileSync(path.join(demo, f), Buffer.alloc(n)); utimesSync(path.join(demo, f), new Date(`${y}-03-05T10:00:00Z`), new Date(`${y}-03-05T10:00:00Z`));
}
const original = tree();

try {
  const t0 = Date.now();
  page = await launch(exe, data);
  await page.until(ready, 'start');
  console.log(`     window usable after ${Date.now() - t0} ms`);
  await set('theme', 'light'); await set('closeToTray', 'false'); await page.eval('location.reload()'); await sleep(300); await page.until(ready);
  await shot('welcome-light-en');
  await page.click('button', 'Add examples');
  await page.until("document.querySelectorAll('nav .count').length===5", 'examples');
  assert.equal(await page.eval("return document.querySelectorAll('.plate-key').length"), 0);
  ok('first start, examples arrive switched off');

  // ---- file rule
  await page.click('nav button', 'File rules'); await page.click('.list button', 'Tidy downloads'); await page.until("document.querySelector('.cards')");
  await page.fill('Folder to tidy', demo);
  await page.click('button', 'Preview');
  await page.until("document.querySelector('.preview tbody')", 'preview');
  assert.deepEqual(tree(), original);
  assert.equal(await page.eval("return document.querySelectorAll('.preview tbody tr').length"), 6);
  await shot('rule-lines-light-en');
  ok('preview lists six files and changes nothing');
  await page.click('.preview button', 'Do this for 6 files');
  await page.until("document.querySelector('.preview.result')", 'result');
  assert.deepEqual(tree(), ['Documents/invoice 0412.pdf', 'Documents/meeting notes.docx', 'Documents/price list.xlsx', 'Old archives/old project.zip', 'Pictures/2025/holiday beach.jpg', 'Pictures/2026/product photo.png', 'film.mp4.crdownload', 'keys.asc']);
  await page.click('.preview button', 'Undo file changes');
  await wait('undo', () => tree().length === original.length && tree().join() === original.join());
  assert.equal(existsSync(path.join(demo, 'Pictures')), false);
  ok('files move and come back');

  // ---- schedule with a rule needs permission
  await page.click('nav button', 'Schedules'); await page.click('.list button', 'Weekly tidy-up'); await page.click('.check', 'Switched on'); await save();
  // In a small window a notice lies over the page: clicks must reach what is below it, but its button must work.
  await page.until("document.querySelector('.toast')", 'notice');
  assert.deepEqual(await page.eval("const hit=e=>{const r=e.getBoundingClientRect();return !!document.elementFromPoint(r.x+r.width/2,r.y+r.height/2)?.closest('.toast')};const t=[...document.querySelectorAll('.toast')].at(-1);return [hit(t.querySelector('span')),hit(t.querySelector('.btn'))]"), [false, true]);
  await page.click('.notice button', 'Show'); await page.until("document.querySelector('.save-bar .name')?.value==='Tidy downloads'");
  await page.click('button', 'Preview'); await page.click('.preview .check');
  await page.click('nav button', 'Desk'); await page.until("document.querySelector('.line li')", 'next run');
  const notices = () => page.eval("return [...document.querySelectorAll('.notice')].map(n=>n.textContent)"); // they go when the program has answered
  await wait('no notices', async () => (await notices()).length === 0).catch(async () => assert.deepEqual(await notices(), []));
  ok('a schedule runs a rule only after permission');

  // ---- profile
  await page.click('nav button', 'Profiles'); await page.click('.list button', 'New profile');
  await name('Write a marker'); await page.click('.editor button', 'Program');
  const marker = path.join(work, 'marker.txt');
  await page.until("document.querySelectorAll('.cards>li').length===1");
  await page.eval("document.querySelector('.cards input').focus()"); await page.send('Input.insertText', { text: 'cmd.exe' });
  await page.fill('Arguments', '/c echo ok>marker.txt'); await page.fill('Working folder', work); await page.click('.check', 'Skip when');
  await page.click('nav button', 'Desk');
  await page.until("document.querySelector('dialog[open]')", 'question about unsaved changes');
  await page.click('dialog button', 'Keep editing');
  await page.click('.foot button', 'Start');
  await wait('marker', () => existsSync(marker));
  rmSync(marker);
  ok('build and start a profile, unsaved changes are protected');

  // ---- a real global shortcut: pressed through Windows, not through the page
  await page.click('nav button', 'Shortcuts'); await page.click('.list button', 'New shortcut'); await name('Marker');
  await choose('Action', 'Start profile'); await page.until("[...document.querySelectorAll('label')].some(l=>l.textContent==='Which one')"); await choose('Which one', 'Write a marker');
  await page.click('.recorder'); await page.until("document.querySelector('.recorder.live')"); await sleep(150);
  const p = { key: 'F23', code: 'F23', windowsVirtualKeyCode: 134, modifiers: 3 };
  await page.send('Input.dispatchKeyEvent', { type: 'rawKeyDown', ...p }); await page.send('Input.dispatchKeyEvent', { type: 'keyUp', ...p });
  await page.until("document.querySelector('.big-caps').textContent==='CtrlAltF23'", 'recorded keys'); await save();
  ps("Add-Type -Namespace W -Name K -MemberDefinition '[DllImport(\"user32.dll\")] public static extern void keybd_event(byte k,byte s,uint f,System.UIntPtr e);'; foreach($k in 17,18,134){[W.K]::keybd_event($k,0,0,[UIntPtr]::Zero)}; foreach($k in 134,18,17){[W.K]::keybd_event($k,0,2,[UIntPtr]::Zero)}");
  await wait('global shortcut', () => existsSync(marker));
  ok('record a shortcut and press it in Windows');

  // ---- window layout on a real window of another program
  helper = spawn('powershell.exe', ['-NoProfile', '-Command', "Add-Type -AssemblyName System.Windows.Forms;$f=New-Object Windows.Forms.Form;$f.Text='DeskOps test window';$f.StartPosition='Manual';$f.Left=60;$f.Top=60;$f.Width=420;$f.Height=320;$f.Show();$f.Hide();$f.Show();[Windows.Forms.Application]::Run($f)"], { windowsHide: true });
  await wait('test window', () => page.eval("const c=await import('./js/core.js');return (await c.call('windows.capture')).windows.some(w=>w.title==='DeskOps test window')"));
  await page.click('nav button', 'Window layouts'); await page.click('.list button', 'New layout'); await name('Test window right');
  await page.click('.editor button', 'Take over open windows'); await page.until("document.querySelector('dialog[open] .checks')");
  await page.eval("for(const l of document.querySelectorAll('dialog .check')){const i=l.querySelector('input'),want=l.textContent.startsWith('DeskOps test window');if(i.checked!==want)i.click()}");
  await page.click('dialog button', 'Take over places'); await page.until("document.querySelectorAll('.win').length===1");
  await page.fill('Title contains', 'DeskOps test'); await choose('Place', 'Right half');
  const bounds = () => page.eval("const c=await import('./js/core.js');const w=(await c.call('windows.capture')).windows.find(w=>w.title==='DeskOps test window').place;return [w.x,w.y,w.w,w.h]");
  const before = await bounds();
  await page.click('.foot button', 'Arrange'); await wait('arranged', async () => (await bounds()).every((v, i) => Math.abs(v - [.5, 0, .5, 1][i]) < .01));
  await page.click('.foot button', 'Put windows back'); await wait('restored', async () => (await bounds()).every((v, i) => Math.abs(v - before[i]) < .01));
  ok('a layout moves a window of another program and puts it back');
  const x = () => page.eval("const i=[...document.querySelectorAll('.tiny input')];return i.map(e=>Number(e.value))");
  const box = await page.eval("const r=document.querySelector('.win').getBoundingClientRect();return[r.x+r.width/2,r.y+r.height/2,document.querySelector('.stage').clientWidth]");
  await page.mouse('mouseMoved', box.slice(0, 2)); await page.mouse('mousePressed', box.slice(0, 2), 1);
  for (let i = 1; i <= 5; i++) await page.mouse('mouseMoved', [box[0] - box[2] / 20 * i, box[1]], 1);
  await page.mouse('mouseReleased', [box[0] - box[2] / 4, box[1]]); await sleep(100);
  assert.equal((await x())[0], 25);
  await page.eval("document.querySelector('.win').focus()"); await page.key('ArrowRight', { vk: 39 });
  assert.ok(Math.abs((await x())[0] - 29.2) < .1, String(await x()));
  await page.click('.save-bar button', 'Discard changes');
  helper.kill(); helper = null;
  ok('move a window in the drawing with mouse and keyboard');

  // ---- restart
  await page.closeWindow();
  page = await launch(exe, data); await page.until(ready);
  assert.equal(await page.eval("return document.querySelectorAll('.plate-key').length"), 1);
  await page.click('nav button', 'History'); await page.until("document.querySelectorAll('.run-list li').length>=5", 'history');
  ok('everything is there after closing and reopening');

  // ---- both languages, both themes, two sizes
  await page.eval(`const c=await import('./js/core.js');const s=await c.call('state');for(const x of s.shortcuts){if(x.name==='Marker')await c.call('item.delete',{kind:'shortcut',id:x.id});else if(x.action.value){x.enabled=true;await c.call('item.save',{kind:'shortcut',item:x})}}
    for(const p of s.profiles)if(p.name==='Write a marker')await c.call('item.delete',{kind:'profile',id:p.id});for(const l of s.layouts)if(l.name.startsWith('Test'))await c.call('item.delete',{kind:'layout',id:l.id});
    const b=s.schedules.map(x=>x.item).find(x=>x.name==='Break');b.enabled=true;await c.call('item.save',{kind:'schedule',item:b})`);
  const audit = `
    const lum=c=>{const[r,g,b]=c.map(v=>{v/=255;return v<=.03928?v/12.92:((v+.055)/1.055)**2.4});return .2126*r+.7152*g+.0722*b};
    const rgb=s=>(s.match(/[\\d.]+/g)||[]).map(Number);
    const back=e=>{for(;e;e=e.parentElement){const c=rgb(getComputedStyle(e).backgroundColor);if(c.length===3||c[3]===1)return c.slice(0,3)}return[255,255,255]};
    const bad=[];
    for(const e of document.querySelectorAll('body *')){
      if(!e.getClientRects().length)continue;
      const own=[...e.childNodes].some(n=>n.nodeType===3&&n.textContent.trim()),text=e.textContent.trim().slice(0,40);
      if(own&&!e.closest('.path')&&/^[a-z]+\\.[a-zA-Z]+$/.test(e.textContent.trim()))bad.push('missing text '+text);
      if(e.matches('button,h1,h2,label,kbd,th')&&e.scrollWidth>e.clientWidth+1)bad.push('clipped '+text);
      if(e.matches('.btn')&&e.getBoundingClientRect().right>innerWidth)bad.push('outside '+text);
      if(e.matches('button,input,select,[role=button]')&&!(e.getAttribute('aria-label')||e.labels?.length||text))bad.push('no name '+e.outerHTML.slice(0,80));
      if(own&&!e.closest(':disabled')&&!e.closest('option')){const a=lum(rgb(getComputedStyle(e).color).slice(0,3)),b=lum(back(e)),k=(Math.max(a,b)+.05)/(Math.min(a,b)+.05);if(k<4.5)bad.push('contrast '+k.toFixed(2)+' '+e.className+' '+text)}
    }
    for(const e of document.querySelectorAll('main,.editor,.page,.list'))if(e.scrollWidth>e.clientWidth+1)bad.push('scrolls sideways '+e.className);
    return [...new Set(bad)]`;
  const found = [];
  const NAV = { en: ['Desk', 'Profiles', 'Shortcuts', 'File rules', 'Schedules', 'Window layouts', 'History', 'Settings'], tr: ['Masa', 'Profiller', 'Kısayollar', 'Dosya kuralları', 'Zamanlamalar', 'Pencere düzenleri', 'Geçmiş', 'Ayarlar'] };
  const FILES = ['desk', 'profile', 'shortcut', 'rule', 'schedule', 'layout', 'history', 'settings'];
  for (const language of ['en', 'tr']) for (const theme of ['light', 'dark']) {
    await set('language', language); await set('theme', theme); await page.eval('location.reload()'); await sleep(250); await page.until(ready);
    for (const [w, hh] of [[1240, 780], [984, 600]]) {
      await page.send('Emulation.setDeviceMetricsOverride', { width: w, height: hh, deviceScaleFactor: 1, mobile: false });
      for (const [i, file] of FILES.entries()) {
        await page.click('nav button', NAV[language][i]); await sleep(60);
        if (i > 0 && i < 6) { await page.click('.list li button'); await page.until("document.querySelector('.save-bar')"); }
        if (file === 'rule') { await page.click('.foot button'); await page.until("document.querySelector('.preview tbody')"); }
        if (file === 'history') { await page.eval("const b=[...document.querySelectorAll('.run-list button')];b.at(-1).getAttribute('aria-expanded')==='true'||b.at(-1).click()"); await page.until("document.querySelector('.steps')"); }
        found.push(...(await page.eval(audit)).map(x => `${language}/${theme}/${w} ${file}: ${x}`));
        if (w > 1000 && (language === 'en' || file === 'rule' || file === 'desk')) await shot(`${file}-${theme}-${language}`);
      }
    }
    await page.send('Emulation.clearDeviceMetricsOverride');
  }
  assert.deepEqual([...new Set(found)], []);
  ok('two languages, two themes, two sizes: texts, names, contrast, clipping');
  assert.deepEqual(page.errors, []);
  ok('no script errors');
  await page.closeWindow(); page = null;

  // ---- hidden start: no window, but the second start brings it up
  const hidden = spawn(exe, ['--tray'], { env: { ...process.env, DESKOPS_DATA: data } });
  const shown = () => ps(`(Get-Process -Id ${hidden.pid}).MainWindowHandle -ne 0`) === 'True';
  await sleep(1500); assert.equal(hidden.exitCode, null); assert.equal(shown(), false);
  spawnSync(exe, [], { env: { ...process.env, DESKOPS_DATA: data } });
  await wait('window after second start', shown);
  const gone = new Promise(r => hidden.once('exit', () => r(true)));
  spawnSync('taskkill', ['/PID', String(hidden.pid)]);
  if (!await Promise.race([gone, sleep(5000)])) { hidden.kill(); throw new Error('The window did not close'); }
  ok('start in the notification area, one instance per data folder');
  console.log(`\n${count} scenarios passed`);
} catch (e) {
  console.error('FAILED', e, page?.errors ?? '');
  await page?.shot(path.join(root, 'tests/window/failure.png')).catch(() => {});
  process.exitCode = 1;
} finally {
  helper?.kill();
  await page?.close();
  await sleep(300);
  if (work.includes('deskops-ui-')) try { rmSync(work, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 }); } catch { /* WebView2 may hold it a moment longer */ }
}
