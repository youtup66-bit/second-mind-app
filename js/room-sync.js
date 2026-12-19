// كروبات الأقسام (العامة وكروب كل كرة) عبر خادم المؤسسة على الشبكة الداخلية، لا عبر الإنترنت.
// الخادم يحفظ الرسائل ويسلّمها لأعضاء كل كروب؛ كل جهاز يسحب ما تغيّر منذ آخر مرة (رقم تسلسلي)،
// ويرفع ما كتبه وما زال ينتظر. «محادثات نت» (المحادثات الخاصة) تبقى على Firebase ولا تمر من هنا.
import { getSetting, setSetting } from './storage.js';
import { ensureLanSession, lanBase } from './lan.js';

const QUICK_MS = 8000;      // طلب عادي
const UPLOAD_MS = 180000;   // رفع ملف كبير على الشبكة الداخلية
const BATCH_BYTES = 6 * 1024 * 1024;

// معرّف هذا الجهاز: أول جهاز للمدير يستلم الرسالة يقيّمها (النقاط والإثراء)، فلا تُحسب مرتين
async function deviceId() {
  let id = await getSetting('deviceId', '');
  if (!id) { id = `d${Math.random().toString(36).slice(2, 12)}${Date.now().toString(36)}`; await setSetting('deviceId', id); }
  return id;
}

async function conn() {
  const token = await ensureLanSession().catch(() => '');
  if (!token) return null;
  return { token, base: await lanBase().catch(() => '') };
}

async function call(method, path, body, ms = QUICK_MS) {
  const c = await conn();
  if (!c?.base) throw Object.assign(new Error('لا جلسة مع خادم المؤسسة.'), { code: 'network' });
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), ms);
  try {
    const res = await fetch(`${c.base}${path}`, {
      method,
      headers: { Authorization: `Bearer ${c.token}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
      cache: 'no-store',
      signal: ctrl.signal,
    });
    const data = await res.json().catch(() => ({}));
    if (!res.ok || !data.ok) throw Object.assign(new Error(data.error || `HTTP ${res.status}`), { status: res.status });
    return data;
  } catch (err) {
    if (err?.status) throw err;
    throw Object.assign(new Error('تعذّر الوصول إلى خادم المؤسسة.'), { code: 'network' });
  } finally { clearTimeout(timer); }
}

// المدير ينشر أعضاء كروبات الكرات من هيكله
export const putServerRooms = (rooms) => call('PUT', '/api/rooms', { rooms: Object.fromEntries(rooms) }, 30000);
// الكروبات التي أنا عضو فيها (المدير: كلها)
export const serverRooms = () => call('GET', '/api/rooms');

// يرفع رسائل (صغيرة معاً، والملف الكبير وحده). يعيد معرّفات ما استلمه الخادم
export async function postRoomMessages(msgs, { importOld = false } = {}) {
  const acked = new Set();
  let i = 0;
  while (i < msgs.length) {
    const batch = [];
    let bytes = 0;
    while (i < msgs.length && batch.length < 200) {
      const size = (msgs[i].image?.length || 0) + (msgs[i].text?.length || 0) * 2 + 500;
      if (batch.length && bytes + size > BATCH_BYTES) break;
      batch.push(msgs[i]); bytes += size; i++;
    }
    const r = await call('POST', '/api/room-messages', { msgs: batch, ...(importOld ? { import: true } : {}) }, bytes > 500000 ? UPLOAD_MS : QUICK_MS * 2);
    for (const id of r.acked || []) acked.add(id);
  }
  return acked;
}

// يسحب ما تغيّر منذ since (صفحة بعد صفحة). onRecord لكل رسالة، ويعيد آخر رقم تسلسلي
export async function pullRoomMessages(since, onRecord) {
  const dev = await deviceId();
  let seq = since;
  for (let page = 0; page < 50; page++) {
    const r = await call('GET', `/api/room-messages?since=${seq}&dev=${encodeURIComponent(dev)}`);
    for (const rec of r.records || []) await onRecord(rec);
    seq = Number(r.seq) || seq;
    if (!r.more) break;
  }
  return seq;
}

export async function roomImage(id) {
  return (await call('GET', `/api/room-messages/image?id=${encodeURIComponent(id)}`, null, UPLOAD_MS)).image || null;
}

// المحادثات الداخلية (l_): إنشاء وتعديل وحذف، وانضمام أو مغادرة (كلٌ يغيّر نفسه)
export const saveServerChat = (chat) => call('POST', '/api/chats', chat);
export const deleteServerChat = (id) => call('POST', '/api/chats/delete', { id });
export const selfServerChat = (id, join) => call('POST', '/api/chats/self', { id, join: !!join });
