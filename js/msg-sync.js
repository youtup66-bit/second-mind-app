// أرشيف محادثات المدير على خادم المؤسسة: كل أجهزة المدير (الهاتف وبرنامج الكمبيوتر) تتطابق معه.
// Firebase ينقل الرسالة مرة واحدة لكل حساب، فيأخذها أول جهاز يستلمها؛ لذلك يرفع كل جهاز ما عنده
// (رسائل جديدة أو تغيّرت) إلى الخادم، ويسحب ما تغيّر على الأجهزة الأخرى. الأحدث يفوز (_at).
// للمدير وحده وعلى الشبكة الداخلية فقط؛ الخادم يرفض غيره.
import { getSetting, setSetting, getGroupMessages, getGroupMessage, putGroupMessageLocal, deleteGroupMessageLocal } from './storage.js';
import { lanOn, ensureLanSession, lanBase } from './lan.js';

const BATCH_BYTES = 6 * 1024 * 1024; // حجم الدفعة الواحدة (الخادم يقبل أكبر قليلاً)
const BATCH_COUNT = 200;
// حقول تخص هذا الجهاز ولا تُرفع
const LOCAL_ONLY = ['acct', '_srv', 'viaServer'];

let running = false, again = false, timer = null;
export function scheduleMsgSync(ms = 3000) {
  clearTimeout(timer);
  timer = setTimeout(() => syncMessages().catch(() => {}), ms);
}

async function ready() {
  if ((await getSetting('orgRole', null)) !== 'manager') return null;
  if (!(await lanOn().catch(() => false))) return null;
  if (!navigator.onLine) return null;
  const token = await ensureLanSession().catch(() => '');
  if (!token) return null;
  return { token, base: await lanBase() };
}

const toServer = (m) => {
  const out = { ...m, _at: m._at || m.receivedAt || m.sentAt || 1 };
  for (const k of LOCAL_ONLY) delete out[k];
  return out;
};

export async function syncMessages() {
  if (running) { again = true; return; }
  running = true;
  try {
    const conn = await ready();
    if (!conn) return;
    if (!(await pull(conn))) return; // خادم قديم بلا أرشيف: لا نرفع شيئاً
    await push(conn);
  } finally {
    running = false;
    if (again) { again = false; scheduleMsgSync(1000); }
  }
}

async function api(conn, method, path, body) {
  const res = await fetch(`${conn.base}${path}`, {
    method,
    headers: { Authorization: `Bearer ${conn.token}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
    body: body ? JSON.stringify(body) : undefined,
    cache: 'no-store',
  });
  if (!res.ok) { const e = new Error(`HTTP ${res.status}`); e.status = res.status; throw e; }
  return res.json();
}

// يرفع ما لم يُرفع بعد (أول مرة: كل الأرشيف)، ثم يعلّمه مرفوعاً إن لم يتغيّر أثناء الرفع
async function push(conn) {
  const all = (await getGroupMessages()).filter((m) => !m._srv);
  const tomb = (await getSetting('groupDeleted', {})) || {};
  const dels = Object.entries(tomb).map(([id, at]) => ({ id, at }));
  let i = 0;
  do {
    const batch = [];
    let bytes = 0;
    while (i < all.length && batch.length < BATCH_COUNT) {
      const m = toServer(all[i]);
      const size = JSON.stringify(m).length;
      if (batch.length && bytes + size > BATCH_BYTES) break; // رسالة كبيرة (ملف) تُرسل وحدها
      batch.push(m);
      bytes += size;
      i++;
    }
    const sendDels = dels.splice(0, 1000);
    if (!batch.length && !sendDels.length) break;
    const r = await api(conn, 'POST', '/api/messages', { msgs: batch, dels: sendDels });
    const acked = new Set(r.acked || []);
    for (const m of batch) {
      if (!acked.has(m.mid || m.id)) continue;
      const cur = await getGroupMessage(m.mid || m.id);
      if (cur && (cur._at || cur.receivedAt || cur.sentAt || 1) === m._at) await putGroupMessageLocal({ ...cur, _at: m._at, _srv: true });
    }
    if ((r.ackedDel || []).length) {
      const left = (await getSetting('groupDeleted', {})) || {};
      for (const id of r.ackedDel) delete left[id];
      await setSetting('groupDeleted', left);
    }
  } while (i < all.length || dels.length);
}

// يسحب ما تغيّر منذ آخر رقم تسلسلي، صفحة بعد صفحة
async function pull(conn) {
  let since = Number(await getSetting('msgSeq', 0)) || 0;
  let events = [];
  for (let page = 0; page < 200; page++) {
    let r;
    try { r = await api(conn, 'GET', `/api/messages?since=${since}`); }
    catch (e) { return e.status !== 404 && page > 0; }
    if (!(await getSetting('msgServer', false))) await setSetting('msgServer', true);
    for (const rec of r.records || []) {
      const ev = await merge(conn, rec);
      if (ev) events.push(ev);
    }
    for (const d of r.deleted || []) {
      const cur = await getGroupMessage(d.id);
      if (cur && (cur._at || 0) <= d.at) { await deleteGroupMessageLocal(d.id); events.push({ type: 'remove', msg: cur }); }
    }
    since = Number(r.seq) || since;
    await setSetting('msgSeq', since);
    if (!r.more) break;
  }
  if (events.length) {
    const { groupEvents } = await import('./group.js');
    // دفعة كبيرة (أول تحميل): تحديث واحد للشاشة بدل حدث لكل رسالة
    if (events.length > 30) groupEvents.dispatchEvent(new CustomEvent('archive', { detail: { count: events.length } }));
    else for (const ev of events) groupEvents.dispatchEvent(new CustomEvent(ev.type, { detail: { msg: ev.msg } }));
  }
  return true;
}

async function merge(conn, rec) {
  const id = rec.mid;
  const cur = await getGroupMessage(id);
  if (cur && (cur._at || 0) >= rec._at) return null; // نسختنا أحدث أو هي نفسها
  const { _seq, hasImage, mid, ...fields } = rec;
  let image = cur?.image || null;
  if (hasImage && !image) {
    try { image = (await api(conn, 'GET', `/api/messages/image?id=${encodeURIComponent(id)}`)).image || null; } catch { /* تُجلب لاحقاً */ }
  }
  const msg = { ...fields, id, image, _srv: true, viaServer: cur ? !!cur.viaServer : true };
  await putGroupMessageLocal(msg);
  return { type: cur ? 'update' : 'message', msg };
}
