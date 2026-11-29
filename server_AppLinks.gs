/**
 * AppLinks.gs - lets the Windows "Elhattab Portals" app share its list of tabs between PCs.
 *
 * Install: in the SAME Apps Script project as ClinicAll.gs: + > Script > name it AppLinks > paste this > Save.
 *          Then Deploy > Manage deployments > pencil > Version: New version > Deploy.
 * Nothing else changes: no sheet is touched, ClinicAll.gs is not edited, the portal keeps working as before.
 * Links are kept in Script Properties ('applinks'). Publishing needs the portal ADMIN password.
 */
var APPLINKS_KEY_ = 'applinks';

function doPost(e) {
  var out;
  try {
    var d = JSON.parse((e && e.postData && e.postData.contents) || '{}');
    if (d.action === 'applinks_get') out = { ok: true, links: applinksRead_() };
    else if (d.action === 'applinks_save') out = applinksSave_(d);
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
