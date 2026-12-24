(function () {
'use strict';

/* ------------------------------------------------------------------ host bridge (with a tiny fake host for previewing in a normal browser) */
var wv = window.chrome && window.chrome.webview;
if (!wv) {
  var listeners = [];
  var emit = function (d) { setTimeout(function () { listeners.forEach(function (f) { f({ data: d }); }); }, 0); };
  var fake = { links: [{ title: 'Assistant', url: 'https://script.google.com/a' }, { title: 'Doctor', url: 'https://script.google.com/b' }, { title: 'Inventory', url: 'https://example.com' }], pin: '' };
  wv = {
    addEventListener: function (t, f) { listeners.push(f); },
    postMessage: function (m) {
      if (m.a === 'select') { emit({ t: 'active', id: m.id }); emit({ t: 'tab', id: m.id, loading: false, canBack: true, canForward: false, host: 'script.google.com' }); }
      if (m.a === 'gear') emit({ t: 'needPin', hasPin: !!fake.pin });
      if (m.a === 'pin') { if (!fake.pin) fake.pin = m.pin; if (m.pin === fake.pin) { emit({ t: 'pinResult', ok: true }); emit({ t: 'adminData', links: fake.links, syncUrl: '', startWithWindows: true, version: '1.0.0' }); } else emit({ t: 'pinResult', ok: false, msg: 'Wrong PIN.' }); }
      if (m.a === 'saveAdmin') { fake.links = m.links; emit({ t: 'saveResult', ok: true }); }
      if (m.a === 'checkUpdate') { emit({ t: 'update', state: 'none', msg: 'You have the latest version.' }); }
    }
  };
  setTimeout(function () {
    emit({ t: 'init', tabs: fake.links.map(function (l, i) { return { id: 't' + (i + 1), title: l.title }; }), active: 't1', version: '1.0.0', firstRun: false });
    emit({ t: 'tab', id: 't1', loading: false, canBack: false, canForward: false, host: 'script.google.com' });
    emit({ t: 'tab', id: 't2', loading: true, canBack: false, canForward: false, host: '' });
    if (location.search.indexOf('full') >= 0) emit({ t: 'win', full: true });
    if (location.search.indexOf('who') >= 0) emit({ t: 'who', name: 'Doctor' });
    if (location.search.indexOf('upd') >= 0) emit({ t: 'update', state: 'ready', version: 'v1.1.0' });
    if (location.search.indexOf('gear') >= 0) wv.postMessage({ a: 'gear' });
  }, 50);
}
function post(o) { try { wv.postMessage(o); } catch (e) {} }

/* ------------------------------------------------------------------ helpers */
function $(id) { return document.getElementById(id); }
function el(tag, cls, text) { var e = document.createElement(tag); if (cls) e.className = cls; if (text != null) e.textContent = text; return e; }
var P = { wa: '<path d="M3.5 20.5l1.3-4.4A8.5 8.5 0 1 1 8 19.3z"/><path d="M9 8.5c0 3.5 3 6.5 6.5 6.5l1-1.8-2.2-1.1-.9.9c-1-.4-2-1.4-2.4-2.4l.9-.9L10.8 7.5z"/>', msg: 'M21 15a2 2 0 0 1-2 2H7l-4 4V5a2 2 0 0 1 2-2h14a2 2 0 0 1 2 2z', back: 'M15 18l-6-6 6-6', fwd: 'M9 18l6-6-6-6', reload: 'M20 12a8 8 0 1 1-2.3-5.7M20 4v5h-5', home: 'M3 11l9-8 9 8M5 10v10h5v-6h4v6h5V10',
  full: 'M4 9V4h5M20 9V4h-5M4 15v5h5M20 15v5h-5', dl: 'M12 4v11M7 11l5 5 5-5M5 20h14', up: 'M6 15l6-6 6 6', down: 'M6 9l6 6 6-6', min: 'M5 12h14', x: 'M6 6l12 12M18 6L6 18', plus: 'M12 5v14M5 12h14',
  lock: '<rect x="5" y="11" width="14" height="9" rx="2"/><path d="M8 11V8a4 4 0 0 1 8 0v3"/>',
  gear: '<circle cx="12" cy="12" r="3"/><path d="M19.4 15a1.7 1.7 0 0 0 .3 1.8l.1.1a2 2 0 1 1-2.8 2.8l-.1-.1a1.7 1.7 0 0 0-1.8-.3 1.7 1.7 0 0 0-1 1.5V21a2 2 0 1 1-4 0v-.1a1.7 1.7 0 0 0-1.1-1.5 1.7 1.7 0 0 0-1.8.3l-.1.1a2 2 0 1 1-2.8-2.8l.1-.1a1.7 1.7 0 0 0 .3-1.8 1.7 1.7 0 0 0-1.5-1H3a2 2 0 1 1 0-4h.1a1.7 1.7 0 0 0 1.5-1.1 1.7 1.7 0 0 0-.3-1.8l-.1-.1a2 2 0 1 1 2.8-2.8l.1.1a1.7 1.7 0 0 0 1.8.3H9a1.7 1.7 0 0 0 1-1.5V3a2 2 0 1 1 4 0v.1a1.7 1.7 0 0 0 1 1.5 1.7 1.7 0 0 0 1.8-.3l.1-.1a2 2 0 1 1 2.8 2.8l-.1.1a1.7 1.7 0 0 0-.3 1.8V9a1.7 1.7 0 0 0 1.5 1H21a2 2 0 1 1 0 4h-.1a1.7 1.7 0 0 0-1.5 1z"/>' };
function svg(name) { var d = P[name]; return '<svg viewBox="0 0 24 24">' + (d.charAt(0) === '<' ? d : '<path d="' + d + '"/>') + '</svg>'; }
var toastTimer = 0;
function toast(msg) { var t = $('toast'); t.textContent = msg; t.className = 'show'; clearTimeout(toastTimer); S.flash = msg; renderToolbar(); toastTimer = setTimeout(function () { t.className = ''; S.flash = ''; renderToolbar(); }, 3500); }

/* ------------------------------------------------------------------ state + browser chrome */
var S = { tabs: [], active: '', upd: { state: 'none' }, adminOpen: false, admin: null, version: '', manual: false, flash: '', who: '', full: false };

function cur() { for (var i = 0; i < S.tabs.length; i++) if (S.tabs[i].id === S.active) return S.tabs[i]; return null; }

function renderTabs() {
  var box = $('tabs'); box.innerHTML = '';
  S.tabs.forEach(function (t) {
    var b = el('button', 'tab' + (t.id === S.active ? ' on' : '')); b.setAttribute('role', 'tab');
    b.appendChild(t.loading ? el('span', 'spin') : el('span', 'badge', (t.title || '?').trim().charAt(0).toUpperCase() || '?'));
    b.appendChild(el('span', 't', t.title || 'Portal'));
    if (t.badge > 0) b.appendChild(el('span', 'cnt', t.badge > 99 ? '99+' : String(t.badge)));
    b.onclick = function () { S.active = t.id; renderAll(); post({ a: 'select', id: t.id }); };
    b.oncontextmenu = function (e) { e.preventDefault(); post({ a: 'tabMenu', id: t.id }); };
    box.appendChild(b);
  });
}
function renderToolbar() {
  var t = cur();
  $('bBack').disabled = !t || !t.canBack; $('bFwd').disabled = !t || !t.canForward;
  $('bReload').disabled = !t; $('bHome').disabled = !t;
  var b = boardTab(), a = $('addr'); a.className = !t ? 'none' : (t.loading ? 'loading' : '') + (t.offline ? ' off' : '');
  var nm = t ? (t.title || 'Portal') : '';
  $('addrText').textContent = S.flash ? S.flash : !t ? 'No portals yet' : (t.offline ? 'No internet connection' : (t.loading ? 'Loading...' : (t.host ? 'Connected' : 'Ready')));
  a.title = t && t.host ? t.host : '';
  // header line and rail, like Elhattab X-Ray
  $('pgTitle').textContent = S.adminOpen ? 'Admin' : (nm || 'Elhattab Dental Clinic');
  $('pgSub').textContent = S.adminOpen ? 'Settings for this PC' : (t && t.offline ? 'Waiting for the internet to come back' : t && t.title === 'WhatsApp' && !t.offline ? 'Press Send in the chat, then Back to return to the patient' : (S.who ? 'Signed in as ' + S.who : 'Elhattab Dental Clinic'));
  $('bMin').hidden = $('bClose').hidden = !S.full;
  $('bFull').title = S.full ? 'Leave full screen (F11)' : 'Full screen (F11)';
  $('spText').textContent = b && t && b.id === t.id ? 'Opening Messages…' : t && t.title === 'WhatsApp' ? 'Opening WhatsApp…' : 'Opening the clinic app…';
  $('bHome').className = 'rb' + (!S.adminOpen && t && !(b && b.id === t.id) && t.title !== 'WhatsApp' ? ' on' : '');
  $('bGear').className = 'rb' + (S.adminOpen ? ' on' : '');
  $('ver').textContent = S.version ? 'v' + S.version : '';
  var u = $('bUpd'), s = S.upd.state;
  u.hidden = !(s === 'ready' || s === 'downloading');
  u.disabled = s !== 'ready';
  var ck = $('bCheck'); ck.hidden = (s === 'ready' || s === 'downloading'); ck.disabled = (s === 'checking'); ck.className = 'rb' + (s === 'checking' ? ' busy' : ''); ck.title = s === 'checking' ? 'Checking...' : 'Check for updates (you have v' + S.version + ')';
  u.textContent = s === 'ready' ? 'Update ready – restart' : 'Updating...';
}
function boardTab() { for (var i = 0; i < S.tabs.length; i++) if (S.tabs[i].title === 'Messages') return S.tabs[i]; return null; }
function waTab() { for (var i = 0; i < S.tabs.length; i++) if (S.tabs[i].title === 'WhatsApp') return S.tabs[i]; return null; }
function mainTab() { for (var i = 0; i < S.tabs.length; i++) if (S.tabs[i].title !== 'Messages' && S.tabs[i].title !== 'WhatsApp') return S.tabs[i]; return null; }
function renderMsg() {
  var w = waTab(), wc = $('waCnt'); $('bWa').hidden = !w;
  if (w) { $('bWa').className = 'rb' + (S.active === w.id && !S.adminOpen ? ' on' : ''); wc.hidden = !(w.badge > 0); wc.textContent = w.badge > 99 ? '99+' : String(w.badge || ''); }
  var b = boardTab(), btn = $('bMsg'), c = $('msgCnt'); btn.hidden = !b; if (!b) return;
  btn.className = 'rb' + (S.active === b.id && !S.adminOpen ? ' on' : '');
  c.hidden = !(b.badge > 0); c.textContent = b.badge > 99 ? '99+' : String(b.badge || '');
}
function goTab(t) { if (!t) return; S.active = t.id; renderAll(); post({ a: 'select', id: t.id }); }
function renderAll() { renderTabs(); renderMsg(); renderToolbar(); }

function setupToolbar() {
  $('bBack').innerHTML = svg('back'); $('bFwd').innerHTML = svg('fwd'); $('bReload').innerHTML = svg('reload');
  $('bHome').innerHTML = svg('home'); $('bFull').innerHTML = svg('full'); $('bGear').innerHTML = svg('gear');
  $('bBack').onclick = function () { post({ a: 'back' }); };
  $('bFwd').onclick = function () { post({ a: 'forward' }); };
  $('bReload').onclick = function () { post({ a: 'reload' }); };
  $('bHome').onclick = function () { var m = mainTab(); if (m && S.active !== m.id) goTab(m); post({ a: 'home' }); };
  $('brand').onclick = function () { var m = mainTab(); if (m && S.active !== m.id) goTab(m); post({ a: 'home' }); };
  $('bMsg').querySelector('.mi').innerHTML = svg('msg');
  $('bMsg').onclick = function () { var b = boardTab(); if (!b) return; goTab(S.active === b.id ? mainTab() : b); };
  $('bWa').querySelector('.mi').innerHTML = svg('wa');
  $('bWa').onclick = function () { var w = waTab(); if (!w) return; goTab(S.active === w.id ? mainTab() : w); };
  $('bFull').onclick = function () { post({ a: 'full' }); };
  $('bGear').onclick = function () { post({ a: 'gear' }); };
  $('bUpd').onclick = function () { post({ a: 'applyUpdate' }); };
  $('bCheck').innerHTML = svg('dl');
  $('bMin').innerHTML = svg('min'); $('bMin').onclick = function () { post({ a: 'min' }); };
  $('bClose').innerHTML = svg('x'); $('bClose').onclick = function () { post({ a: 'close' }); };
  Array.prototype.forEach.call(document.querySelectorAll('.rb,.sb'), function (x) { x.setAttribute('aria-label', x.title); });
  $('bCheck').onclick = function () { S.manual = true; S.upd = { state: 'checking' }; renderToolbar(); toast('Checking for updates...'); post({ a: 'checkUpdate' }); };
}

/* ------------------------------------------------------------------ PIN dialog */
function closeModal() { $('modal').hidden = true; $('modal').innerHTML = ''; }
function pinModal(hasPin) {
  var m = $('modal'); m.innerHTML = ''; m.hidden = false;
  var d = el('div', 'dlg');
  d.appendChild(el('h3', '', hasPin ? 'Admin PIN' : 'Create your admin PIN'));
  d.appendChild(el('p', '', hasPin ? 'Enter the PIN to change the portals.' : 'Choose a PIN (at least 4 characters). You will need it every time you change the portals.'));
  var a = el('input'); a.type = 'password'; a.placeholder = 'PIN'; d.appendChild(a);
  var b = null; if (!hasPin) { b = el('input'); b.type = 'password'; b.placeholder = 'Type the PIN again'; d.appendChild(b); }
  var err = el('div', 'err'); d.appendChild(err);
  var line = el('div', 'line'), cancel = el('button', 'btn', 'Cancel'), ok = el('button', 'btn pri', hasPin ? 'Open admin' : 'Create PIN');
  line.appendChild(cancel); line.appendChild(ok); d.appendChild(line); m.appendChild(d);
  function go() {
    err.textContent = '';
    if (!hasPin) { if (a.value.length < 4) { err.textContent = 'The PIN must be at least 4 characters.'; return; } if (a.value !== b.value) { err.textContent = 'The two PINs are not the same.'; return; } }
    else if (!a.value) { err.textContent = 'Type the PIN.'; return; }
    ok.disabled = true; post({ a: 'pin', pin: a.value });
  }
  function quit() { closeModal(); post({ a: 'cancelAdmin' }); }
  ok.onclick = go; cancel.onclick = quit;
  d.onkeydown = function (e) { if (e.key === 'Enter') go(); if (e.key === 'Escape') quit(); };
  S.pinErr = function (msg) { ok.disabled = false; err.textContent = msg || 'Wrong PIN.'; a.select(); };
  setTimeout(function () { a.focus(); }, 30);
}

function whatsNew(m) {
  var md = $('modal'); md.innerHTML = ''; md.hidden = false;
  var d = el('div', 'dlg'); d.appendChild(el('h3', '', 'Updated to version ' + m.version)); d.appendChild(el('p', '', "What's new:"));
  var ul = el('ul'); ul.style.cssText = 'margin:0 0 16px;padding-left:20px;line-height:1.6;font-size:14px';
  (m.lines || []).forEach(function (t) { ul.appendChild(el('li', '', t)); }); d.appendChild(ul);
  var line = el('div', 'line'), ok = el('button', 'btn pri', 'OK'); line.appendChild(ok); d.appendChild(line); md.appendChild(d);
  function done() { closeModal(); post({ a: 'cancelAdmin' }); }
  ok.onclick = done; d.onkeydown = function (e) { if (e.key === 'Enter' || e.key === 'Escape') done(); }; setTimeout(function () { ok.focus(); }, 30);
}

/* ------------------------------------------------------------------ admin panel */
function openAdmin(d) {
  S.adminOpen = true;
  S.admin = { links: (d.links || []).map(function (l) { return { title: l.title, url: l.url, refresh: l.refresh || 0 }; }), syncUrl: d.syncUrl || '', start: !!d.startWithWindows, version: d.version || '', board: d.boardOn !== false, tray: d.trayOn !== false, full: d.startFull !== false, idle: d.idleMin == null ? 30 : d.idleMin, act: d.actOn !== false, actStatus: d.actStatus || '', newPin: '', showPin: false, sync: { msg: '', cls: '' }, upd: { msg: '', cls: '' } };
  closeModal(); $('admin').hidden = false; renderAdmin(); renderAll();
}
function closeAdmin() { S.adminOpen = false; S.admin = null; $('admin').hidden = true; $('admin').innerHTML = ''; renderAll(); }
function grabAdmin() {   // copy what is typed into memory before any redraw
  var A = S.admin; if (!A) return;
  var rows = document.querySelectorAll('.lrow');
  for (var i = 0; i < rows.length && i < A.links.length; i++) { var ins = rows[i].querySelectorAll('input'); A.links[i].title = ins[0].value; A.links[i].url = ins[1].value; var sl = rows[i].querySelector('select'); A.links[i].refresh = sl ? Number(sl.value) : 0; }
  var s = $('fSync'); if (s) A.syncUrl = s.value;
  var c = $('fStart'); if (c) A.start = c.checked;
  var bd = $('fBoard'); if (bd) A.board = bd.checked;
  var tr = $('fTray'); if (tr) A.tray = tr.checked; var sf = $('fFull'); if (sf) A.full = sf.checked; var id = $('fIdle'); if (id) A.idle = parseInt(id.value, 10) || 0; var ac = $('fAct'); if (ac) A.act = ac.checked;
  var p = $('fNewPin'); if (p) A.newPin = p.value;
}
function iconBtn(name, title, fn, cls) { var b = el('button', 'ib' + (cls ? ' ' + cls : '')); b.title = title; b.innerHTML = svg(name); b.onclick = fn; return b; }

function renderAdmin() {
  var A = S.admin, root = $('admin'); root.innerHTML = '';
  var w = el('div', 'wrap');
  var head = el('div', 'head'), hl = el('div');
  hl.appendChild(el('h1', '', 'Admin')); hl.appendChild(el('p', '', 'This app opens the Elhattab One App. Settings for this PC.'));
  head.appendChild(hl); w.appendChild(head);

  // links
  var c1 = el('div', 'card'); c1.appendChild(el('h2', '', 'Portals')); c1.appendChild(el('p', 'sub', 'Each one becomes a tab, in this order. Use any link that starts with https://. Auto-refresh only reloads when nobody has used the PC for a minute, so typing is never lost.'));
  if (!A.links.length) c1.appendChild(el('p', 'sub', 'No portals yet. Press "Add portal".'));
  A.links.forEach(function (l, i) {
    var r = el('div', 'lrow'); r.appendChild(el('span', 'num', String(i + 1)));
    var t = el('input'); t.type = 'text'; t.value = l.title; t.placeholder = 'Tab name'; t.maxLength = 40; r.appendChild(t);
    var u = el('input'); u.type = 'url'; u.value = l.url; u.placeholder = 'https://...'; r.appendChild(u);
    var sel = el('select'); sel.title = 'Reload this portal automatically when the PC is idle';
    [[0, 'No auto-refresh'], [1, 'Every 1 min'], [2, 'Every 2 min'], [5, 'Every 5 min'], [10, 'Every 10 min'], [15, 'Every 15 min'], [30, 'Every 30 min'], [60, 'Every hour']].forEach(function (o) { var op = el('option', '', o[1]); op.value = o[0]; if (Number(l.refresh || 0) === o[0]) op.selected = true; sel.appendChild(op); });
    r.appendChild(sel);
    var mini = el('div', 'mini');
    mini.appendChild(iconBtn('up', 'Move left', function () { grabAdmin(); if (i > 0) { var x = A.links[i]; A.links[i] = A.links[i - 1]; A.links[i - 1] = x; } renderAdmin(); }));
    mini.appendChild(iconBtn('down', 'Move right', function () { grabAdmin(); if (i < A.links.length - 1) { var x = A.links[i]; A.links[i] = A.links[i + 1]; A.links[i + 1] = x; } renderAdmin(); }));
    mini.appendChild(iconBtn('x', 'Remove', function () { grabAdmin(); A.links.splice(i, 1); renderAdmin(); }, 'del'));
    r.appendChild(mini); c1.appendChild(r);
  });
  var add = el('button', 'btn', '+ Add portal'); add.onclick = function () { grabAdmin(); A.links.push({ title: '', url: 'https://', refresh: 0 }); renderAdmin(); var ins = document.querySelectorAll('.lrow input'); if (ins.length) ins[ins.length - 2].focus(); };
  c1.appendChild(add); c1.hidden = true; w.appendChild(c1);   // one fixed link now: the portal list is not used

  // sharing
  var c2 = el('div', 'card'); c2.appendChild(el('h2', '', 'Messages'));
  c2.appendChild(el('p', 'sub', 'Paste your Assistant Portal link (ends with /exec). Publish once, and every PC that has the same link will get your list when it opens.'));
  var si = el('input'); si.type = 'url'; si.id = 'fSync'; si.value = A.syncUrl; si.placeholder = 'https://script.google.com/macros/s/.../exec'; c2.appendChild(si);
  var l2 = el('div', 'line'), pull = el('button', 'btn', 'Get links from portal');
  pull.onclick = function () { grabAdmin(); setSync('Working...', ''); post({ a: 'pull', url: A.syncUrl }); };
  var pw = el('input'); pw.type = 'password'; pw.id = 'fPw'; pw.placeholder = 'Portal admin password'; pw.style.maxWidth = '240px';
  var pub = el('button', 'btn pri', 'Publish to all PCs');
  pub.onclick = function () { grabAdmin(); var p = $('fPw').value; if (!p) { setSync('Type the portal admin password first.', 'bad'); return; } setSync('Working...', ''); post({ a: 'publish', url: A.syncUrl, pw: p, links: A.links }); $('fPw').value = ''; };
  l2.appendChild(pull); c2.appendChild(l2); l2.hidden = true; si.hidden = true; c2.querySelector('.sub').hidden = true;
  var l3 = el('div', 'line'); l3.appendChild(pw); l3.appendChild(pub); c2.appendChild(l3); l3.hidden = true;
  var st = el('div', 'status ' + A.sync.cls, A.sync.msg); st.id = 'sSync'; c2.appendChild(st);
  var lb2 = el('label', 'chk'), cb2 = el('input'); cb2.type = 'checkbox'; cb2.id = 'fBoard'; cb2.checked = A.board; lb2.appendChild(cb2); lb2.appendChild(el('span', '', 'Show the Messages button (team notes, with a Windows pop-up for new notes)')); lb2.style.marginTop = '14px'; c2.appendChild(lb2); w.appendChild(c2);

  // this PC
  var c3 = el('div', 'card'); c3.appendChild(el('h2', '', 'This PC'));
  var lab = el('label', 'chk'), cb = el('input'); cb.type = 'checkbox'; cb.id = 'fStart'; cb.checked = A.start; lab.appendChild(cb); lab.appendChild(el('span', '', 'Open this app when Windows starts')); c3.appendChild(lab);
  var lf = el('label', 'chk'), cf = el('input'); cf.type = 'checkbox'; cf.id = 'fFull'; cf.checked = A.full; lf.appendChild(cf); lf.appendChild(el('span', '', 'Open in full screen (F11 switches it)')); c3.appendChild(lf);
  var lt = el('label', 'chk'), ct = el('input'); ct.type = 'checkbox'; ct.id = 'fTray'; ct.checked = A.tray; lt.appendChild(ct); lt.appendChild(el('span', '', 'Keep running in the tray when I close the window (so pop-ups keep arriving)')); c3.appendChild(lt);
  var la = el('label', 'chk'), ca = el('input'); ca.type = 'checkbox'; ca.id = 'fAct'; ca.checked = A.act; la.appendChild(ca); la.appendChild(el('span', '', 'Activity log: count what is used and what goes wrong on this PC (no patient details) and send it to the clinic app, so Claude can suggest fixes' + (A.actStatus ? ' (last: ' + A.actStatus + ')' : ''))); c3.appendChild(la);
  var li = el('div', 'line'), si2 = el('select'); si2.id = 'fIdle'; [[0, 'Never'], [5, '5 minutes'], [10, '10 minutes'], [15, '15 minutes'], [30, '30 minutes'], [60, '1 hour'], [120, '2 hours']].forEach(function (o) { var op = el('option', '', o[1]); op.value = o[0]; si2.appendChild(op); }); si2.value = A.idle; li.appendChild(el('span', '', 'Sign out automatically when nobody uses this PC for ')); li.appendChild(si2); li.style.margin = '8px 0'; c3.appendChild(li);
  if (!A.showPin) { var cp = el('button', 'btn', 'Change admin PIN'); cp.onclick = function () { grabAdmin(); A.showPin = true; renderAdmin(); $('fNewPin').focus(); }; c3.appendChild(cp); }
  else { var np = el('input'); np.type = 'password'; np.id = 'fNewPin'; np.value = A.newPin; np.placeholder = 'New PIN (at least 4 characters) – applied when you press Save'; c3.appendChild(np); }
  w.appendChild(c3);

  // updates
  var c4 = el('div', 'card'); c4.appendChild(el('h2', '', 'Updates'));
  c4.appendChild(el('div', 'ver', 'Version ' + A.version + ' – updates are downloaded automatically and installed when the app opens.'));
  var cu = el('button', 'btn', 'Check for updates now'); cu.onclick = function () { setUpd('Checking...', ''); post({ a: 'checkUpdate' }); };
  c4.appendChild(cu);
  var lg = el('button', 'btn', 'Open problem log'); lg.style.marginInlineStart = '8px'; lg.onclick = function () { post({ a: 'openLog' }); }; c4.appendChild(lg);
  var su = el('div', 'status ' + A.upd.cls, A.upd.msg); su.id = 'sUpd'; c4.appendChild(su); w.appendChild(c4);

  var foot = el('div', 'foot'), cancel = el('button', 'btn', 'Cancel'), save = el('button', 'btn pri', 'Save');
  cancel.onclick = function () { post({ a: 'cancelAdmin' }); closeAdmin(); };
  save.onclick = function () {
    grabAdmin();
    for (var i = 0; i < A.links.length; i++) { if (!A.links[i].title.trim()) { toast('Portal ' + (i + 1) + ' needs a tab name.'); return; } if (!/^https?:\/\/\S+$/i.test(A.links[i].url.trim())) { toast('Portal ' + (i + 1) + ': the link must start with https://'); return; } }
    post({ a: 'saveAdmin', links: A.links, syncUrl: A.syncUrl.trim(), startWithWindows: A.start, boardOn: A.board, trayOn: A.tray, startFull: A.full, idleMin: A.idle, actOn: A.act, newPin: A.newPin });
  };
  foot.appendChild(cancel); foot.appendChild(save); w.appendChild(foot);
  root.appendChild(w);
}
function setSync(msg, cls) { if (!S.admin) return; S.admin.sync = { msg: msg, cls: cls }; var e = $('sSync'); if (e) { e.textContent = msg; e.className = 'status ' + cls; } }
function setUpd(msg, cls) { if (!S.admin) return; S.admin.upd = { msg: msg, cls: cls }; var e = $('sUpd'); if (e) { e.textContent = msg; e.className = 'status ' + cls; } }

/* ------------------------------------------------------------------ messages from the app */
function mergeTab(m) { for (var i = 0; i < S.tabs.length; i++) if (S.tabs[i].id === m.id) { var t = S.tabs[i]; t.loading = !!m.loading; t.canBack = !!m.canBack; t.canForward = !!m.canForward; t.host = m.host || ''; t.offline = !!m.offline; t.badge = m.badge || 0; } }
wv.addEventListener('message', function (e) {
  var m = e.data; if (typeof m === 'string') { try { m = JSON.parse(m); } catch (x) { return; } }
  if (!m || !m.t) return;
  switch (m.t) {
    case 'init': case 'tabs':
      if (m.version) S.version = m.version;
      S.tabs = (m.tabs || []).map(function (x) { return { id: x.id, title: x.title }; }); S.active = m.active || ''; renderAll();
      if (m.t === 'init' && m.firstRun) post({ a: 'gear' }); break;
    case 'active': S.active = m.id; if (m.admin === false) { closeModal(); if (S.adminOpen) closeAdmin(); } renderAll(); break;
    case 'tab': mergeTab(m); renderAll(); break;
    case 'win': S.full = !!m.full; renderToolbar(); break;
    case 'who': S.who = m.name || ''; renderToolbar(); break;
    case 'needPin': pinModal(m.hasPin); break;
    case 'pinResult': if (!m.ok && S.pinErr) S.pinErr(m.msg); break;
    case 'adminData': openAdmin(m); break;
    case 'saveResult': if (m.ok) { closeAdmin(); toast('Saved'); } else toast(m.msg || 'Could not save.'); break;
    case 'syncResult':
      if (m.ok && m.links && m.links.length && S.admin) { var old = S.admin.links; S.admin.links = m.links.map(function (l) { var o = old.filter(function (x) { return x.url === l.url; })[0]; return { title: l.title, url: l.url, refresh: o ? o.refresh : 0 }; }); grabAdminKeepSync(m.msg); }
      else setSync(m.msg || '', m.ok ? 'good' : 'bad');
      break;
    case 'update':
      S.upd = { state: m.state, version: m.version }; renderToolbar();
      if (S.manual && m.state === 'ready') { S.manual = false; toast('Installing ' + m.version + ' and restarting...'); setTimeout(function () { post({ a: 'applyUpdate' }); }, 700); }
      else if (S.manual && (m.state === 'none' || m.state === 'error')) { S.manual = false; toast(m.msg || 'You have the latest version.'); }
      if (S.admin) { var good = m.state === 'ready' || m.state === 'none'; setUpd(m.state === 'ready' ? 'Version ' + m.version + ' is ready. Use the "Update ready" button at the top.' : (m.msg || (m.state === 'downloading' ? 'Downloading ' + m.version + '...' : '')), m.state === 'error' ? 'bad' : (good ? 'good' : '')); }
      break;
    case 'toast': toast(m.msg); break;
    case 'whatsnew': whatsNew(m); break;
  }
});
function grabAdminKeepSync(msg) { if (S.admin) S.admin.sync = { msg: msg || '', cls: 'good' }; renderAdmin(); }

/* ------------------------------------------------------------------ keyboard */
document.addEventListener('keydown', function (e) {
  if (e.key === 'F5' || (e.ctrlKey && e.key.toLowerCase() === 'r')) { e.preventDefault(); post({ a: 'reload' }); }
  else if (e.key === 'F11') { e.preventDefault(); post({ a: 'full' }); }
  else if (e.altKey && e.key === 'ArrowLeft') post({ a: 'back' });
  else if (e.altKey && e.key === 'ArrowRight') post({ a: 'forward' });
  else if (e.ctrlKey && e.shiftKey && e.key.toLowerCase() === 'a') { e.preventDefault(); post({ a: 'gear' }); }
  else if (e.ctrlKey && e.key === 'Tab' && S.tabs.length > 1 && !S.adminOpen) {
    e.preventDefault(); var i = 0; for (var k = 0; k < S.tabs.length; k++) if (S.tabs[k].id === S.active) i = k;
    var n = S.tabs[(i + (e.shiftKey ? S.tabs.length - 1 : 1)) % S.tabs.length]; S.active = n.id; renderAll(); post({ a: 'select', id: n.id });
  }
  else if (e.ctrlKey && /^[1-9]$/.test(e.key) && !S.adminOpen) { var t = S.tabs[Number(e.key) - 1]; if (t) { e.preventDefault(); S.active = t.id; renderAll(); post({ a: 'select', id: t.id }); } }
});

setupToolbar(); renderAll();
})();
