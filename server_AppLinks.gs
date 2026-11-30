/**
 * AppLinks.gs - lets the Windows "Elhattab Portals" app share its list of tabs between PCs.
 *
 * Install: in the SAME Apps Script project as ClinicAll.gs: + > Script > name it AppLinks > paste this > Save.
 *          Then Deploy > Manage deployments > pencil > Version: New version > Deploy.
 * Nothing else changes: no sheet is touched, ClinicAll.gs is not edited, the portal keeps working as before.
 * Links are kept in Script Properties ('applinks'). Publishing needs the portal ADMIN password.
 *
 * v2: also the MESSAGE BOARD used by the app's "Messages" tab. Notes are kept in a new sheet called "Messages"
 *     (created the first time). People sign in with their portal name + password (the Doctor uses the admin password),
 *     so every note is stamped with who wrote it and when. No existing sheet is touched.
 */
var APPLINKS_KEY_ = 'applinks';

function doPost(e) {
  var out;
  try {
    var d = JSON.parse((e && e.postData && e.postData.contents) || '{}');
    if (d.action === 'applinks_get') out = { ok: true, links: applinksRead_() };
    else if (d.action === 'applinks_save') out = applinksSave_(d);
    else if (String(d.action || '').indexOf('board_') === 0) out = boardHandle_(d);
    else out = { ok: false, msg: 'Unknown request.' };
  } catch (err) {
    out = { ok: false, msg: 'Bad request.' };
  }
  return ContentService.createTextOutput(JSON.stringify(out)).setMimeType(ContentService.MimeType.JSON);
}

function applinksRead_() {
  try {
    var a = JSON.parse(PropertiesService.getScriptProperties().getProperty(APPLINKS_KEY_) || '[]');
    return Array.isArray(a) ? a : [];
  } catch (e) { return []; }
}

function applinksSave_(d) {
  var props = PropertiesService.getScriptProperties(), cache = CacheService.getScriptCache();
  var fails = Number(cache.get('fail_admin') || 0);                              // same lock-out counter as "remove patient"
  if (fails >= CFG.MAX_FAILS) return { ok: false, msg: 'Too many wrong attempts. Try again in ' + CFG.LOCK_MINUTES + ' minutes.' };
  var stored = props.getProperty('admin');
  if (!stored || stored !== hash_(String(d.pw || ''))) {
    cache.put('fail_admin', String(fails + 1), CFG.LOCK_MINUTES * 60);
    return { ok: false, msg: 'Wrong admin password.' };
  }
  cache.remove('fail_admin');

  var src = Array.isArray(d.links) ? d.links : [], list = [];
  if (!src.length) return { ok: false, msg: 'Add at least one link first.' };
  if (src.length > 20) return { ok: false, msg: 'Maximum 20 links.' };
  for (var i = 0; i < src.length; i++) {
    var title = String((src[i] && src[i].title) || '').trim().slice(0, 40);
    var url = String((src[i] && src[i].url) || '').trim();
    if (!/^https:\/\/\S+$/i.test(url) || url.length > 400) return { ok: false, msg: 'Every link must start with https:// (link ' + (i + 1) + ').' };
    list.push({ title: title || ('Portal ' + (i + 1)), url: url });
  }
  var json = JSON.stringify(list);
  if (json.length > 8000) return { ok: false, msg: 'The links are too long in total. Remove some.' };
  props.setProperty(APPLINKS_KEY_, json);
  return { ok: true, msg: 'Published ' + list.length + ' link(s). Other PCs update the next time the app opens.', links: list };
}


/* ======================= MESSAGE BOARD ======================= */
var BOARD_SHEET_ = 'Messages';
var BOARD_MAX_TEXT_ = 500;

function boardSheet_(ss) {
  var sh = ss.getSheetByName(BOARD_SHEET_);
  if (sh) {                                                        // older sheet: add the new columns I:L (existing data is never touched)
    if (!String(sh.getRange(1, 9).getValue())) {
      sh.getRange(1, 9, 1, 4).setValues([['Urgent', 'Remind at', 'Seen by', 'Reminded']]).setBackground('#334E3D').setFontColor('#C2A44D').setFontWeight('bold');
      sh.getRange('J:J').setNumberFormat('dd mmm yyyy hh:mm');
    }
    return sh;
  }
  sh = ss.insertSheet(BOARD_SHEET_);
  sh.getRange(1, 1, 1, 12).setValues([['ID', 'Time', 'From', 'To', 'Message', 'Done', 'Done by', 'Done at', 'Urgent', 'Remind at', 'Seen by', 'Reminded']])
    .setBackground('#334E3D').setFontColor('#C2A44D').setFontWeight('bold');
  sh.getRange('J:J').setNumberFormat('dd mmm yyyy hh:mm');
  sh.setFrozenRows(1);
  sh.getRange('B:B').setNumberFormat('dd mmm yyyy hh:mm');
  sh.getRange('H:H').setNumberFormat('dd mmm yyyy hh:mm');
  [50, 130, 110, 110, 420, 60, 110, 130].forEach(function (w, i) { sh.setColumnWidth(i + 1, w); });
  sh.getRange('E:E').setWrap(true);
  return sh;
}

function boardNames_() { return assistantNames_().concat([CFG.DOCTOR]); }

function boardHandle_(d) {
  var act = String(d.action), name = String(d.name || '').trim();
  if (act === 'board_names') return { ok: true, names: boardNames_() };
  if (boardNames_().indexOf(name) < 0) return { ok: false, msg: 'Wrong name or password.' };
  var a = auth_(name, d.pw);                       // same checks and lock-out as the portal
  if (!a.ok) { if (String(d.pw || '').indexOf(TKP_) === 0) a.expired = true; return a; }   // old token -> the app asks to sign in again
  if (act === 'board_login') {
    var pw = String(d.pw || '');
    return pw.indexOf(TKP_) === 0 ? { ok: true } : { ok: true, token: newToken_(name) };
  }
  if (act === 'board_list') { var L = boardList_(name, d); boardTouch_(name, d, L); return L; }
  if (act === 'board_logout') { boardDrop_(name, d); return { ok: true }; }
  if (act === 'board_post') return boardPost_(name, d);
  if (act === 'board_done') return boardDone_(name, d);
  if (act === 'board_delete') return boardDelete_(name, d);
  return { ok: false, msg: 'Unknown request.' };
}

function boardList_(me, d) {
  var sh = boardSheet_(ss_()), last = sh.getLastRow(), tz = tz_(), out = [];
  if (last >= 2) {
    var from = Math.max(2, last - 149);
    var markSeen = !!(d && d.seen), now = Date.now();
    sh.getRange(from, 1, last - from + 1, 12).getValues().forEach(function (r, i) {
      if (!r[0] || !(r[1] instanceof Date)) return;
      var to = String(r[3]);
      if (to !== 'Everyone' && to !== me && String(r[2]) !== me) return;          // private notes are only returned to sender / receiver
      var seen = String(r[10] || '').split(';').filter(String).map(function (x) { var q = x.split('|'); return { n: q[0], ms: Number(q[1]) || 0 }; });
      if (markSeen && String(r[2]) !== me && !seen.some(function (x) { return x.n === me; })) {      // "seen by": only the reader's own name is added
        seen.push({ n: me, ms: now });
        sh.getRange(from + i, 11).setValue(seen.map(function (x) { return x.n + '|' + x.ms; }).join(';'));
      }
      out.push({ id: Number(r[0]), ts: r[1].getTime(), t: Utilities.formatDate(r[1], tz, 'dd MMM HH:mm'), from: String(r[2]), to: to, text: String(r[4]),
        done: String(r[5]) === 'Yes', doneBy: String(r[6]), doneAt: r[7] instanceof Date ? Utilities.formatDate(r[7], tz, 'dd MMM HH:mm') : '',
        urgent: String(r[8]) === 'Yes', remind: r[9] instanceof Date ? r[9].getTime() : 0,
        seen: seen.map(function (x) { return { n: x.n, t: Utilities.formatDate(new Date(x.ms), tz, 'HH:mm') }; }) });
    });
  }
  return { ok: true, me: me, now: Date.now(), msgs: out, names: boardNames_() };
}

function boardPost_(me, d) {
  var text = String(d.text || '').trim();
  if (!text) return { ok: false, msg: 'Write a message first.' };
  if (text.length > BOARD_MAX_TEXT_) return { ok: false, msg: 'The message is too long (maximum ' + BOARD_MAX_TEXT_ + ' characters).' };
  var to = String(d.to || 'Everyone').trim();
  if (to !== 'Everyone' && boardNames_().indexOf(to) < 0) return { ok: false, msg: 'Unknown receiver.' };
  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    var sh = boardSheet_(ss_()), last = sh.getLastRow(), id = 1;
    if (last >= 2) id = Number(sh.getRange(last, 1).getValue()) + 1 || last;
    var row = last + 1;
    var rem = Number(d.remind) || 0, remD = '';
    if (rem && rem > Date.now() - 60000 && rem < Date.now() + 30 * 86400000) remD = new Date(rem);      // reminder time (at most 30 days ahead)
    sh.getRange(row, 1, 1, 10).setValues([[id, new Date(), me, to, text, '', '', '', d.urgent ? 'Yes' : '', remD]]);
    sh.getRange(row, 2).setNumberFormat('dd mmm yyyy hh:mm');
    if (remD) sh.getRange(row, 10).setNumberFormat('dd mmm yyyy hh:mm');
    return { ok: true, id: id };
  } finally { lock.releaseLock(); }
}

function boardFind_(sh, id) {
  var last = sh.getLastRow();
  if (last < 2) return -1;
  var v = sh.getRange(2, 1, last - 1, 1).getValues();
  for (var i = v.length - 1; i >= 0; i--) if (Number(v[i][0]) === Number(id)) return i + 2;
  return -1;
}

function boardDone_(me, d) {
  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    var sh = boardSheet_(ss_()), row = boardFind_(sh, d.id);
    if (row < 0) return { ok: false, msg: 'That message is gone.' };
    var r = sh.getRange(row, 3, 1, 2).getValues()[0];
    if (String(r[1]) !== 'Everyone' && String(r[1]) !== me && String(r[0]) !== me) return { ok: false, msg: 'Not allowed.' };
    if (d.done) { sh.getRange(row, 6, 1, 3).setValues([['Yes', me, new Date()]]); sh.getRange(row, 8).setNumberFormat('dd mmm yyyy hh:mm'); }
    else sh.getRange(row, 6, 1, 3).setValues([['', '', '']]);
    return { ok: true };
  } finally { lock.releaseLock(); }
}

function boardDelete_(me, d) {
  var lock = LockService.getScriptLock();
  lock.waitLock(20000);
  try {
    var sh = boardSheet_(ss_()), row = boardFind_(sh, d.id);
    if (row < 0) return { ok: true };
    var from = String(sh.getRange(row, 3).getValue());
    if (from !== me && me !== CFG.DOCTOR) return { ok: false, msg: 'Only the writer or the Doctor can delete a message.' };
    sh.deleteRow(row);
    return { ok: true };
  } finally { lock.releaseLock(); }
}


/* ---------- who is signed in to the app right now (kept in the script cache, no sheet needed) ---------- */
var BOARD_PRES_KEY_ = 'board_presence';

function boardPresLoad_() {
  try { return JSON.parse(CacheService.getScriptCache().get(BOARD_PRES_KEY_) || '{}'); } catch (e) { return {}; }
}

function boardTouch_(me, d, out) {
  var lock = LockService.getScriptLock(), now = Date.now(), p, list = [];
  lock.waitLock(10000);
  try {
    p = boardPresLoad_();
    p[me + '|' + String(d.pc || '?').slice(0, 30)] = { n: me, pc: String(d.pc || '?').slice(0, 30), v: String(d.ver || '').slice(0, 12), t: now };
    Object.keys(p).forEach(function (k) { if (now - p[k].t > 600000) delete p[k]; });        // forget after 10 minutes
    CacheService.getScriptCache().put(BOARD_PRES_KEY_, JSON.stringify(p), 21600);
  } finally { lock.releaseLock(); }
  Object.keys(p).forEach(function (k) { var x = p[k]; list.push({ name: x.n, pc: x.pc, ver: x.v, ago: Math.round((now - x.t) / 1000), online: now - x.t < 180000 }); });
  list.sort(function (a, b) { return a.ago - b.ago; });
  out.sessions = list;
}

function boardDrop_(me, d) {
  var lock = LockService.getScriptLock();
  lock.waitLock(10000);
  try {
    var p = boardPresLoad_();
    delete p[me + '|' + String(d.pc || '?').slice(0, 30)];
    CacheService.getScriptCache().put(BOARD_PRES_KEY_, JSON.stringify(p), 21600);
  } finally { lock.releaseLock(); }
}
