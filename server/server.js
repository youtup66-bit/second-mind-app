// خادم عقلي الثاني الداخلي: بلا تبعيات خارجية، يعمل على Termux (أندرويد) وعلى Linux بالكود نفسه.
// يقدّم: ملفات التطبيق، و/health لاختبار الاتصال، و/api/* لمهام الحسابات (الشريحة الأولى).
// تشغيل:            node server/server.js
// إنشاء حساب:       node server/server.js adduser <اسم_المستخدم> <كلمة_المرور>
// المنفذ الافتراضي 8080 (PORT=8443 node server/server.js). بيانات الخادم في server/data/ (لا تُرفع إلى Git).
const http = require('http');
const https = require('https');
const fs = require('fs');
const path = require('path');
const crypto = require('crypto');
const os = require('os');
const { execFile } = require('child_process');
const { Transform } = require('stream');
const { pipeline } = require('stream/promises');

const PORT = Number(process.env.PORT) || 8080;
const HOST = process.env.HOST || '0.0.0.0'; // يستقبل من الشبكة المحلية
const HTTPS_ONLY = process.env.AQLI_HTTPS_ONLY === '1';
const HTTP_HOST = HTTPS_ONLY ? '127.0.0.1' : HOST;
const TLS_PFX = process.env.AQLI_PFX;
const HTTPS_PORT = Number(process.env.AQLI_HTTPS_PORT) || 8443;
const SERVER_DNS_NAME = String(process.env.AQLI_DNS_NAME || '').trim();
const SERVER_ADAPTER_MAC = String(process.env.AQLI_ADAPTER_MAC || '').trim();
const ROOT = path.resolve(__dirname, '..'); // جذر المشروع (فيه index.html)
// مجلد البيانات: خارج مجلد الكود حتى لا يمسّه التحديث، ويُحدَّد بمتغير AQLI_DATA (الافتراضي server/data)
const DATA = process.env.AQLI_DATA ? path.resolve(process.env.AQLI_DATA) : path.join(__dirname, 'data');
const USERS_FILE = path.join(DATA, 'users.json');
const TASKS_FILE = path.join(DATA, 'tasks.json');
const STRUCTURE_FILE = path.join(DATA, 'structure.json');
const APPLIED_FILE = path.join(DATA, 'applied.json'); // معرّفات العمليات المطبّقة (لمنع التكرار)
// نقاط المنتسبين وأعمالها (A112): مصدرها الخادم، يقرؤها ويكتبها المدير فقط (مخفية عن الموظفين)
const POINTS_FILE = path.join(DATA, 'points.json');
const POINTS_META = ['works', 'auto', 'since']; // orgWorks و pointsAuto و pointsSince في التطبيق
// أرشيف محادثات المدير: نسخة واحدة على الخادم تتطابق معها كل أجهزته (الهاتف وبرنامج الكمبيوتر).
// النصوص في ملف واحد، والصور كل واحدة في ملف لئلا يكبر ملف الأرشيف. للمدير وحده، ولا تعرضه لوحة الإدارة.
const MSGS_FILE = path.join(DATA, 'messages.json');
const MSG_IMG_DIR = path.join(DATA, 'msg-images');
const MAX_MSG_IMAGE = 30 * 1024 * 1024; // نحو 25 ميجابايت كأكبر ملف مقطّع في التطبيق
const MSG_ID = /^[A-Za-z0-9_-]{1,120}$/;
const MAX_MSG_BODY = 34 * 1024 * 1024; // دفعة واحدة قد تحمل ملفاً كبيراً
// كروبات الأقسام (العامة وكروب كل كرة) على الشبكة الداخلية: ينشر المدير أعضاء كل كروب من هيكله،
// ويحفظ الخادم رسائلها ويسلّمها لأعضائها الحاليين فقط (من يُضاف لكروب يصله أرشيفه). المحادثات الخاصة («محادثات نت») ليست هنا.
const ROOMS_FILE = path.join(DATA, 'rooms.json');
const ROOM_MSGS_FILE = path.join(DATA, 'room-messages.json');
const ROOM_IMG_DIR = path.join(DATA, 'room-images');
// general العامة، وn_ كروب كرة، وl_ محادثة داخلية ينشئها عضو (خاصة: لأعضائها فقط، لا يراها المدير ولا المطوّر ولا لوحة الإدارة)
const ROOM_ID = /^(general|n_[A-Za-z0-9_-]{1,100}|l_[A-Za-z0-9_-]{1,100})$/;
const UID_RE = /^[A-Za-z0-9_-]{1,128}$/;
const MAX_ROOM_IMAGE = 36 * 1000 * 1000; // أكبر ملف يرسله التطبيق (نحو 25 ميجابايت بعد الترميز)
const MAX_ROOM_BODY = 40 * 1024 * 1024;
const MAX_ROOMS = 2000;
const MAX_APPLIED = 5000;
const UPDATE_FILE = path.join(DATA, 'update.json'); // نقطة الرجوع: الالتزام السابق والفرع
const UPDATE_BRANCHES = ['main', 'dev']; // الفروع المسموح بالتحديث منها فقط
const APP_RELEASES_FILE = path.join(DATA, 'app-releases.json');
const APP_RELEASES_DIR = path.join(DATA, 'app-releases');
const APP_RELEASE_CHANNELS = new Set(['main', 'dev']);
const MAX_APP_APK = 200 * 1024 * 1024;
const MAX_APP_RELEASES = 50;
const KEEP_APP_APKS = 5;
const WEB_RELEASES_FILE = path.join(DATA, 'web-releases.json');
const ACTIVE_WEB_FILE = path.join(DATA, 'active-web.json');
const WEB_RELEASES_DIR = path.join(DATA, 'web-releases');
const WEB_STAGING_DIR = path.join(DATA, 'web-staging');
// هل ملفات نسخة الويب ما زالت محفوظة على الخادم (index.html موجود في مجلدها)
const webReleaseStored = (id) => /^[a-f0-9]{32}$/.test(String(id || '')) &&
  fs.existsSync(path.join(WEB_RELEASES_DIR, String(id), 'index.html'));
const MAX_WEB_FILES = 800;
const MAX_WEB_FILE = 32 * 1024 * 1024;
const MAX_WEB_TOTAL = 180 * 1024 * 1024;
const MAX_WEB_RELEASES = 50;
const KEEP_WEB_RELEASES = 5;
const MAX_STRUCTURE = 2 * 1024 * 1024; // 2MB
const MAX_SYNC = 8 * 1024 * 1024; // صندوق المزامنة: يتسع لترحيل النقاط أول مرة
const ADMIN_FILE = path.join(DATA, 'admin.json');
const ADMIN_HTML = path.join(__dirname, 'admin.html');
const STARTED = Date.now();
const LOCAL = new Set(['127.0.0.1', '::1', '::ffff:127.0.0.1']);
const adminSessions = new Map(); // token -> exp
const VERSION = fs.readFileSync(path.join(ROOT, 'sw.js'), 'utf8').match(/const VERSION = (\d+)/)?.[1] || '0';
const MAX_BODY = 1024 * 1024; // 1MB
const MAX_TASKS = 500;
const ROLES = ['manager', 'head', 'assistant', 'member', 'developer']; // مدير، مسؤول، معاون، موظف، مطوّر (A113)
// ما يراه المطوّر (A113): يقرره المدير «كامل» أو «مخصص» بنداً بنداً، والخادم يفرضه.
// المحادثات الخاصة (الثنائية) لا تظهر للمطوّر أبداً، حتى مع الصلاحيات الكاملة.
const DEV_PERMS_FILE = path.join(DATA, 'dev-perms.json');
const DEV_ITEMS = ['structure', 'members', 'rooms', 'roomContent', 'points', 'reports', 'tasks'];
const DEV_DEFAULT = { mode: 'custom', items: { structure: true, members: true, rooms: true, roomContent: false, points: false, reports: false, tasks: false } };
function devPerms() {
  const p = readJson(DEV_PERMS_FILE, null);
  if (!p || (p.mode !== 'full' && p.mode !== 'custom')) return { ...DEV_DEFAULT, items: { ...DEV_DEFAULT.items } };
  const items = {};
  for (const k of DEV_ITEMS) items[k] = !!(p.items || {})[k];
  return { mode: p.mode, items, at: p.at || 0 };
}
// هل يُسمح لهذا الحساب بهذا البند؟ غير المطوّر تحكمه قواعد كل مسار كما هي
const devCan = (role, item) => role !== 'developer' || devPerms().mode === 'full' || !!devPerms().items[item];
const STRUCTURE_TYPES = new Set(['dept', 'division', 'unit', 'section', 'custom', 'personnel', 'employee']);
const roleOf = (name) => (users()[name] || {}).role || 'member';
const SESSION_MS = 30 * 24 * 3600 * 1000; // 30 يوماً
const LOCK_MS = 5 * 60 * 1000; // بعد 8 محاولات فاشلة لحساب، يُقفل خمس دقائق

const TYPES = {
  '.html': 'text/html; charset=utf-8', '.js': 'text/javascript; charset=utf-8', '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8', '.webmanifest': 'application/manifest+json', '.svg': 'image/svg+xml',
  '.png': 'image/png', '.jpg': 'image/jpeg', '.ico': 'image/x-icon', '.woff2': 'font/woff2',
};

// ---------- التخزين ----------
function readJson(file, fallback) {
  try { return JSON.parse(fs.readFileSync(file, 'utf8')); } catch { return fallback; }
}
// حالة النقاط: { records: {id: سجل مع _at}, deleted: {id: وقت الحذف}, meta: {works,auto,since}, metaAt: {...}, imported }
function readPoints() {
  const p = readJson(POINTS_FILE, null) || {};
  return { records: p.records || {}, deleted: p.deleted || {}, meta: p.meta || {}, metaAt: p.metaAt || {}, imported: !!p.imported, savedAt: p.savedAt || 0 };
}
const cleanPointRec = (r) => {
  if (!r || typeof r !== 'object' || typeof r.id !== 'string' || !r.id || r.id.length > 120) return null;
  const { acct, ...rest } = r; // نطاق الحساب على الجهاز لا يُحفظ على الخادم
  return rest;
};
// تطبيق عملية نقاط واحدة؛ الأحدث يفوز لكل سجل ولكل إعداد
function applyPointsOp(state, op) {
  const at = Number(op.at) || Date.now();
  const d = op.data || {};
  if (op.kind === 'point') {
    const rec = cleanPointRec(d);
    if (!rec) return false;
    const cur = state.records[rec.id];
    if ((cur && Number(cur._at) > at) || Number(state.deleted[rec.id]) > at) return true; // أقدم من الموجود
    state.records[rec.id] = { ...rec, _at: at };
    delete state.deleted[rec.id];
    return true;
  }
  if (op.kind === 'pointDel') {
    const id = String(d.id || '');
    if (!id || id.length > 120) return false;
    const cur = state.records[id];
    if (cur && Number(cur._at) > at) return true;
    delete state.records[id];
    state.deleted[id] = at;
    return true;
  }
  if (op.kind === 'pointsMeta') {
    for (const k of POINTS_META) {
      if (!(k in d)) continue;
      if (Number(state.metaAt[k]) > at) continue;
      state.meta[k] = d[k];
      state.metaAt[k] = at;
    }
    return true;
  }
  if (op.kind === 'pointsImport') {
    // ترحيل ما في هاتف المدير أول مرة: يُدمج دون أن يمحو ما على الخادم
    for (const r of Array.isArray(d.records) ? d.records.slice(0, 50000) : []) {
      const rec = cleanPointRec(r);
      if (rec && !state.records[rec.id] && !state.deleted[rec.id]) state.records[rec.id] = { ...rec, _at: Number(r._at) || at };
    }
    for (const k of POINTS_META) if (d.meta && k in d.meta && !(k in state.metaAt)) { state.meta[k] = d.meta[k]; state.metaAt[k] = at; }
    state.imported = true;
    return true;
  }
  return false;
}
// حالة الأرشيف: { seq, records: {mid: رسالة بلا صورة مع _at و_seq وhasImage}, deleted: {mid: {at, _seq}} }
function readMsgs() {
  const m = readJson(MSGS_FILE, null) || {};
  return { seq: Number(m.seq) || 0, records: m.records || {}, deleted: m.deleted || {} };
}
const msgImageFile = (mid) => path.join(MSG_IMG_DIR, `${mid}.txt`);
// رسالة واحدة: الأحدث يفوز (_at). الصورة تُحفظ في ملفها، ويبقى في السجل hasImage فقط
function applyMsg(state, raw) {
  if (!raw || typeof raw !== 'object') return false;
  const mid = String(raw.mid || raw.id || '');
  if (!MSG_ID.test(mid)) return false;
  const at = Number(raw._at) || 0;
  const cur = state.records[mid];
  if ((cur && Number(cur._at) >= at) || Number(state.deleted[mid]?.at) >= at) return true; // الموجود أحدث أو مساوٍ
  const { image, acct, _srv, viaServer, id, ...rest } = raw; // نطاق الحساب وحالة المزامنة على الجهاز لا تُحفظ
  let hasImage = !!cur?.hasImage;
  if (typeof image === 'string' && image) {
    if (image.length > MAX_MSG_IMAGE) return false;
    fs.mkdirSync(MSG_IMG_DIR, { recursive: true });
    fs.writeFileSync(msgImageFile(mid), image);
    hasImage = true;
  }
  state.records[mid] = { ...rest, mid, _at: at, _seq: ++state.seq, hasImage };
  delete state.deleted[mid];
  return true;
}
function applyMsgDel(state, raw) {
  const mid = String(raw?.id || '');
  const at = Number(raw?.at) || 0;
  if (!MSG_ID.test(mid) || !at) return false;
  if (Number(state.records[mid]?._at) > at) return true;
  delete state.records[mid];
  state.deleted[mid] = { at, _seq: ++state.seq };
  fs.rmSync(msgImageFile(mid), { force: true });
  return true;
}
// ---- كروبات الأقسام ----
function readRooms() {
  const r = readJson(ROOMS_FILE, null) || {};
  return { rooms: r.rooms || {}, chats: r.chats || {}, at: Number(r.at) || 0 };
}
const isPrivateChat = (id) => String(id).startsWith('l_');
function readRoomMsgs() {
  const m = readJson(ROOM_MSGS_FILE, null) || {};
  return { seq: Number(m.seq) || 0, records: m.records || {} };
}
const roomImageFile = (mid) => path.join(ROOM_IMG_DIR, `${mid}.txt`);
// هل يرى هذا الحساب كروب هذه الكرة؟ المدير كل الكروبات، والعامة لكل حساب مربوط فعّال، والباقي لأعضائه
function inRoom(who, roomId, roomsState) {
  if (!who.uid) return false;
  if (isPrivateChat(roomId)) { // المحادثات الخاصة لأعضائها وحدهم، دون استثناء
    const c = roomsState.chats[roomId];
    return !!c && Array.isArray(c.members) && c.members.includes(who.uid);
  }
  if (who.role === 'manager') return true;
  if (who.role === 'developer') return devCan('developer', 'roomContent');
  if (roomId === 'general') return true;
  const r = roomsState.rooms[roomId];
  return !!r && Array.isArray(r.members) && r.members.includes(who.uid);
}
// حقل صغير اختياري (تأشير عمل أو معاونون): يُقبل إن كان صغيراً فقط
const smallJson = (v, max = 20000) => {
  if (v === undefined || v === null) return undefined;
  try { return JSON.stringify(v).length <= max ? v : undefined; } catch { return undefined; }
};

function writeJson(file, data) {
  fs.mkdirSync(DATA, { recursive: true });
  const tmp = `${file}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(data));
  fs.renameSync(tmp, file); // كتابة ذرية: لا يتلف الملف إن انقطعت الكهرباء أثناء الكتابة
}
const users = () => readJson(USERS_FILE, {});
const allTasks = () => readJson(TASKS_FILE, {});

// ---------- إعدادات المؤسسة ورمز الربط (A110) ----------
// managerEmail: بريد Gmail لمسؤول القسم (المدير)؛ صاحب هذا البريد وحده يصبح مديراً على الخادم عند دخوله.
const ORG_FILE = path.join(DATA, 'org-settings.json');
const orgSettings = () => readJson(ORG_FILE, {});
const STAFF_DOMAIN = 'staff.example.com'; // المنتسب يسجّل في التطبيق باسم مستخدم يصير بريده username@STAFF_DOMAIN
const LINK_MAX_FAILS = 10; // بعدها يُقفل الحساب، ويُنشئ المسؤول حساباً جديداً
// رمز ربط دائم سهل القراءة: 8 أحرف بلا حروف ملتبسة (0/O و1/I). 256 يقبل القسمة على 32 فلا انحياز.
const LINK_ALPHABET = 'ABCDEFGHJKLMNPQRSTUVWXYZ23456789';
function newLinkCode() {
  let out = '';
  for (const b of crypto.randomBytes(8)) out += LINK_ALPHABET[b % LINK_ALPHABET.length];
  return out;
}
const validLinkCode = (c) => /^[A-Z0-9]{6,16}$/.test(c);
function sameCode(a, b) {
  const x = Buffer.from(String(a)), y = Buffer.from(String(b));
  return x.length === y.length && crypto.timingSafeEqual(x, y);
}
// يفصل هوية Firebase عن الحساب: تعود مهامه إلى اسم المستخدم فلا تضيع، وتُلغى جلساته. لا يحفظ all (يحفظه المستدعي).
function unlinkFirebase(all, name) {
  const rec = all[name];
  if (!rec || !rec.firebaseUid) return;
  const uid = rec.firebaseUid;
  const tasks = allTasks();
  if (Array.isArray(tasks[uid])) {
    if (!Array.isArray(tasks[name]) || tasks[name].length === 0) tasks[name] = tasks[uid];
    else tasks[`${name}.unlinked-${Date.now()}`] = tasks[uid]; // لا نكتب فوق مهام قديمة؛ نحفظ الاثنتين
    delete tasks[uid];
    writeJson(TASKS_FILE, tasks);
  }
  delete rec.firebaseUid;
  delete rec.firebaseLink;
  dropSessions((x) => x.user === name);
}

// ---------- كلمات المرور ----------
function hashPassword(password, salt = crypto.randomBytes(16).toString('hex')) {
  const hash = crypto.scryptSync(password, salt, 64).toString('hex');
  return { salt, hash };
}
function checkPassword(password, rec) {
  if (!rec.salt || !rec.hash) return false; // حساب بانتظار التفعيل
  const { hash } = hashPassword(password, rec.salt);
  return crypto.timingSafeEqual(Buffer.from(hash, 'hex'), Buffer.from(rec.hash, 'hex'));
}

// ---------- الجلسات والقفل ----------
// الجلسات محفوظة على القرص (لا تضيع عند إعادة تشغيل الخادم)، ومفتاحها بصمة SHA-256 للرمز لا الرمز نفسه،
// فتسرّب الملف لا يكشف رموزاً صالحة. الجلسة { user, uid, exp }: uid فارغ لجلسة كلمة المرور القديمة،
// ومعرّف Firebase لجلسة بُودلت برمز Firebase (تبقى صالحة دون إنترنت حتى تنتهي).
const SESSIONS_FILE = path.join(DATA, 'sessions.json');
const FIREBASE_WEB_FILE = path.join(DATA, 'firebase-web-config.json');
// يقبل لصقة firebaseConfig كما هي من وحدة تحكم Firebase (كائن JavaScript لا JSON صارم)
function parseFirebaseWebConfig(text) {
  const src = String(text || '').slice(0, 8000);
  const pick = (key) => {
    const m = new RegExp(`["']?${key}["']?\\s*:\\s*["']([^"'\\r\\n]{1,200})["']`).exec(src);
    return m ? m[1].trim() : '';
  };
  const cfg = {};
  for (const key of ['apiKey', 'authDomain', 'projectId', 'storageBucket', 'messagingSenderId', 'appId']) {
    const v = pick(key);
    if (v) cfg[key] = v;
  }
  if (!cfg.apiKey || !cfg.authDomain || !cfg.projectId || !cfg.appId) throw new Error('اللصقة ناقصة: يلزم apiKey وauthDomain وprojectId وappId.');
  if (!/^[A-Za-z0-9_-]{20,80}$/.test(cfg.apiKey) || !/^[a-z0-9-]{4,40}$/.test(cfg.projectId)) throw new Error('قيم firebaseConfig غير صالحة.');
  const project = process.env.AQLI_PROJECT_ID;
  if (project && cfg.projectId !== project) throw new Error(`المشروع في اللصقة (${cfg.projectId}) يختلف عن مشروع الخادم (${project}).`);
  return cfg;
}
const MAX_SESSIONS_PER_USER = 10;
const tokenKey = (token) => crypto.createHash('sha256').update(token).digest('hex');
const sessions = new Map(Object.entries(readJson(SESSIONS_FILE, {})).filter(([, s]) => s && s.exp > Date.now()));
const failures = new Map(); // اسم المستخدم -> { n, until }

function saveSessions() {
  try { writeJson(SESSIONS_FILE, Object.fromEntries(sessions)); }
  catch (err) { console.error('تعذّر حفظ الجلسات:', err.message); }
}
function newSession(user, uid = '') {
  const token = crypto.randomBytes(32).toString('hex');
  const now = Date.now();
  for (const [k, s] of sessions) if (s.exp < now) sessions.delete(k);
  // نُبقي أحدث الجلسات فقط لكل حساب (هاتف وحاسوب ومتصفح...) حتى لا يكبر الملف بلا حد
  const mine = [...sessions].filter(([, s]) => s.user === user).sort((a, b) => a[1].created - b[1].created);
  while (mine.length >= MAX_SESSIONS_PER_USER) sessions.delete(mine.shift()[0]);
  sessions.set(tokenKey(token), { user, uid, created: now, exp: now + SESSION_MS });
  saveSessions();
  return { token, exp: now + SESSION_MS };
}
function dropSessions(match) {
  let changed = false;
  for (const [k, s] of sessions) if (match(s)) { sessions.delete(k); changed = true; }
  if (changed) saveSessions();
}
async function userFromAuth(req) {
  const m = /^Bearer (.+)$/.exec(req.headers.authorization || '');
  if (!m) return null;
  const token = m[1];
  if (/^[0-9a-f]{64}$/.test(token)) {
    const key = tokenKey(token);
    const s = sessions.get(key);
    if (!s || s.exp < Date.now()) { if (s) { sessions.delete(key); saveSessions(); } return null; }
    const rec = users()[s.user];
    if (!rec) return null;
    // جلسة Firebase تبقى صالحة ما دام الحساب مرتبطاً بالهوية نفسها؛ إلغاء الربط يُبطلها فوراً
    if (s.uid) {
      if (rec.firebaseUid !== s.uid) return null;
      return rec.disabled ? { disabled: true, uid: s.uid } : { username: s.user, uid: s.uid };
    }
    return !rec.disabled && !rec.firebaseUid ? { username: s.user, uid: '' } : null;
  }
  let uid;
  try { uid = await verifyFirebaseToken(firebaseBearer(req)); } catch { return null; }
  const found = Object.entries(users()).find(([, rec]) => rec.firebaseUid === uid);
  if (!found) return { unlinked: true, uid };
  if (found[1].disabled) return { disabled: true, uid };
  return { username: found[0], uid };
}

// ---------- أدوات الطلب والرد ----------
function sendJson(res, status, obj) {
  res.writeHead(status, { 'Content-Type': 'application/json; charset=utf-8', 'Cache-Control': 'no-store' });
  res.end(JSON.stringify(obj));
}
function readBody(req, max = MAX_BODY) {
  return new Promise((resolve, reject) => {
    let size = 0;
    const chunks = [];
    req.on('data', (c) => {
      size += c.length;
      if (size > max) { reject(Object.assign(new Error('too large'), { status: 413 })); req.destroy(); return; }
      chunks.push(c);
    });
    req.on('end', () => {
      try { resolve(chunks.length ? JSON.parse(Buffer.concat(chunks).toString('utf8')) : {}); }
      catch { reject(Object.assign(new Error('bad json'), { status: 400 })); }
    });
    req.on('error', reject);
  });
}
async function saveApkUpload(req, destination) {
  const declaredSize = Number(req.headers['content-length']);
  if (Number.isFinite(declaredSize) && declaredSize > MAX_APP_APK) {
    req.resume();
    throw Object.assign(new Error('حجم APK يتجاوز 200 ميجابايت'), { status: 413 });
  }

  const temporary = `${destination}.${crypto.randomBytes(8).toString('hex')}.tmp`;
  const digest = crypto.createHash('sha256');
  let size = 0;
  let prefix = Buffer.alloc(0);
  const validate = new Transform({
    transform(chunk, encoding, callback) {
      size += chunk.length;
      if (size > MAX_APP_APK) return callback(Object.assign(new Error('حجم APK يتجاوز 200 ميجابايت'), { status: 413 }));
      if (prefix.length < 4) prefix = Buffer.concat([prefix, chunk.subarray(0, 4 - prefix.length)]);
      digest.update(chunk);
      callback(null, chunk);
    },
  });

  try {
    await pipeline(req, validate, fs.createWriteStream(temporary, { flags: 'wx' }));
    if (size < 4 || prefix[0] !== 0x50 || prefix[1] !== 0x4b) {
      throw Object.assign(new Error('الملف المرفوع لا يبدو كملف APK صالح'), { status: 400 });
    }
    fs.renameSync(temporary, destination);
    return { size, sha256: digest.digest('hex') };
  } catch (error) {
    try { fs.unlinkSync(temporary); } catch { /* لا يوجد ملف مؤقت بعد فشل الكتابة */ }
    throw error;
  }
}

function safeWebPath(value) {
  if (typeof value !== 'string' || !value || value.length > 240 || value.includes('\\') || value.includes('\0') || !/^[A-Za-z0-9._/-]+$/.test(value)) return false;
  const parts = value.split('/');
  if (parts.some((part) => !part || part === '.' || part === '..' || part.startsWith('.'))) return false;
  const rootFiles = new Set(['index.html', 'sw.js', 'manifest.webmanifest']);
  const allowedDirs = new Set(['js', 'css', 'icons', 'assets', 'fonts', 'images', 'models', 'audio', 'sounds']);
  if (parts.length === 1 && !rootFiles.has(value)) return false;
  if (parts.length > 1 && !allowedDirs.has(parts[0])) return false;
  return /\.(html|js|mjs|css|json|webmanifest|svg|png|jpe?g|webp|ico|woff2?|ttf|otf|wasm|bin|mp3|ogg|wav)$/i.test(value);
}

function parseWebVersion(source) {
  const match = /(?:const|let)\s+VERSION\s*=\s*['"]?(\d+)['"]?/.exec(source);
  return match ? Number(match[1]) : 0;
}

async function saveWebFile(req, destination) {
  const declaredSize = Number(req.headers['content-length']);
  if (!Number.isFinite(declaredSize) || declaredSize < 1 || declaredSize > MAX_WEB_FILE) {
    req.resume();
    throw Object.assign(new Error('حجم ملف الويب غير صالح أو يتجاوز الحد المسموح'), { status: 413 });
  }
  fs.mkdirSync(path.dirname(destination), { recursive: true });
  const temporary = `${destination}.${crypto.randomBytes(8).toString('hex')}.tmp`;
  let size = 0;
  const limit = new Transform({
    transform(chunk, encoding, callback) {
      size += chunk.length;
      if (size > MAX_WEB_FILE) return callback(Object.assign(new Error('حجم ملف الويب يتجاوز الحد المسموح'), { status: 413 }));
      callback(null, chunk);
    },
  });
  try {
    await pipeline(req, limit, fs.createWriteStream(temporary, { flags: 'wx' }));
    if (size !== declaredSize) throw Object.assign(new Error('حجم الملف المستلم لا يطابق المعلن'), { status: 400 });
    fs.renameSync(temporary, destination);
    return size;
  } catch (error) {
    try { fs.unlinkSync(temporary); } catch { /* لا يوجد ملف مؤقت */ }
    throw error;
  }
}

// ---------- نسخ بيانات الجهاز (رمز Firebase) ----------
const FB_CERTS_URL = 'https://www.googleapis.com/robot/v1/metadata/x509/securetoken@system.gserviceaccount.com';
const MAX_BACKUP = 25 * 1024 * 1024;
let certCache = { at: 0, certs: {} };
async function fbCerts() {
  if (Date.now() - certCache.at < 3600000 && Object.keys(certCache.certs).length) return certCache.certs;
  const r = await fetch(FB_CERTS_URL);
  if (!r.ok) throw new Error('certs unavailable');
  certCache = { at: Date.now(), certs: await r.json() };
  return certCache.certs;
}
const b64url = (x) => Buffer.from(x.replace(/-/g, '+').replace(/_/g, '/'), 'base64');
function firebaseBearer(req) {
  const m = /^Bearer (.+)$/.exec(req.headers.authorization || '');
  if (!m || (!req.socket.encrypted && !LOCAL.has(req.socket.remoteAddress))) throw new Error('HTTPS required');
  return m[1];
}
// يتحقق من توقيع رمز Firebase ومشروعه، ويُعيد معرّف المستخدم (uid)
// يعيد UID صاحب الرمز (للاستعمالات التي لا تحتاج غيره)
async function verifyFirebaseToken(token) { return (await verifyFirebaseClaims(token)).sub; }
// يتحقق من رمز Firebase ويعيد محتواه (sub والبريد...)
async function verifyFirebaseClaims(token) {
  const parts = String(token || '').split('.');
  if (parts.length !== 3) throw new Error('bad token');
  const [h, p, sig] = parts;
  const header = JSON.parse(b64url(h).toString('utf8'));
  const payload = JSON.parse(b64url(p).toString('utf8'));
  // لا قيمة افتراضية هنا: خادم بلا مشروع مضبوط يرفض الرموز بدل أن يقبل رموز مشروع التجربة.
  // سكربتات Windows Admin تضبط AQLI_PROJECT_ID دائماً عند التشغيل.
  const project = process.env.AQLI_PROJECT_ID;
  if (!project) throw new Error('AQLI_PROJECT_ID غير مضبوط على الخادم');
  if (header.alg !== 'RS256' || typeof header.kid !== 'string' || !header.kid) throw new Error('alg');
  const pem = (await fbCerts())[header.kid];
  if (!pem) throw new Error('kid');
  const ok = crypto.createVerify('RSA-SHA256').update(`${h}.${p}`).verify(pem, b64url(sig));
  if (!ok) throw new Error('signature');
  const now = Math.floor(Date.now() / 1000);
  if (payload.aud !== project || payload.iss !== `https://securetoken.google.com/${project}`) throw new Error('project');
  if (!Number.isSafeInteger(payload.exp) || !Number.isSafeInteger(payload.iat) ||
      !Number.isSafeInteger(payload.auth_time) || payload.exp <= now || payload.iat > now + 300 ||
      payload.exp - payload.iat > 3900 || payload.auth_time > now + 300 || payload.auth_time > payload.iat + 300 ||
      typeof payload.sub !== 'string' || !/^[A-Za-z0-9_-]{1,128}$/.test(payload.sub) ||
      (payload.user_id !== undefined && payload.user_id !== payload.sub)) throw new Error('claims');
  return payload;
}
const backupFile = (uid) => path.join(DATA, 'backups', `${uid.replace(/[^A-Za-z0-9_-]/g, '')}.json`);

// ---------- واجهة /api ----------
async function handleApi(req, res, pathname) {
  // نسخ بيانات الجهاز: يُرسل الجهاز رمز Firebase، والخادم يتحقق منه ثم يحفظ النسخة باسم صاحبها
  if (pathname === '/api/backup' && req.method === 'POST') {
    let uid;
    try { uid = await verifyFirebaseToken(firebaseBearer(req)); } catch { return sendJson(res, 401, { ok: false, error: 'unauthorized' }); }
    const body = await readBody(req, MAX_BACKUP);
    fs.mkdirSync(path.join(DATA, 'backups'), { recursive: true });
    const file = backupFile(uid);
    fs.writeFileSync(`${file}.tmp`, JSON.stringify({ at: Date.now(), data: body }));
    fs.renameSync(`${file}.tmp`, file);
    return sendJson(res, 200, { ok: true, at: Date.now() });
  }
  if (pathname === '/api/backup/info' && req.method === 'GET') {
    let uid;
    try { uid = await verifyFirebaseToken(firebaseBearer(req)); } catch { return sendJson(res, 401, { ok: false, error: 'unauthorized' }); }
    try { const j = JSON.parse(fs.readFileSync(backupFile(uid), 'utf8')); return sendJson(res, 200, { ok: true, at: j.at }); }
    catch { return sendJson(res, 200, { ok: true, at: 0 }); }
  }

  // ربط حساب Firebase بحساب المؤسسة برمز الربط الدائم الذي يحفظه المسؤول مع اسم المنتسب (A110).
  // اسم المستخدم يؤخذ من هوية Firebase نفسها (سجّله المنتسب في التطبيق)، فلا يُستعمل رمز حساب مع هوية شخص آخر.
  // كل رمز خاطئ يُحسب على الحساب ويُحفظ؛ بعد 10 محاولات يُقفل، ويُنشئ المسؤول حساباً جديداً.
  if (pathname === '/api/link' && req.method === 'POST') {
    let claims;
    try { claims = await verifyFirebaseClaims(firebaseBearer(req)); }
    catch { return sendJson(res, 401, { ok: false, error: 'unauthorized' }); }
    const uid = claims.sub;
    const body = await readBody(req, 16 * 1024);
    const [local, domain] = String(claims.email || '').trim().toLowerCase().split('@');
    const own = domain === STAFF_DOMAIN ? local : '';
    const asked = String(body.username || '').trim().toLowerCase();
    if (own && asked && asked !== own) return sendJson(res, 401, { ok: false, error: 'link_wrong_user' });
    const name = own || asked;
    const code = String(body.code || '').trim().toUpperCase();
    const all = users();
    const rec = all[name];
    if (!rec || !code) return sendJson(res, 401, { ok: false, error: 'link_unknown' });
    if (rec.linkLocked) return sendJson(res, 403, { ok: false, error: 'link_locked' });
    if (rec.disabled) return sendJson(res, 403, { ok: false, error: 'account_disabled' });
    if (rec.firebaseUid && rec.firebaseUid !== uid) return sendJson(res, 409, { ok: false, error: 'link_conflict' });
    const existing = Object.entries(all).find(([u, r]) => r.firebaseUid === uid && u !== name);
    if (existing) return sendJson(res, 409, { ok: false, error: 'uid_already_linked' });
    const valid = (rec.linkCode && sameCode(code, rec.linkCode)) ||
      (rec.firebaseLink && rec.firebaseLink.exp > Date.now() && checkPassword(code, rec.firebaseLink)) ||
      (rec.invite && rec.invite.exp > Date.now() && checkPassword(code, rec.invite.code));
    if (!valid) {
      rec.linkFails = (rec.linkFails || 0) + 1;
      if (rec.linkFails >= LINK_MAX_FAILS) rec.linkLocked = true;
      all[name] = rec;
      writeJson(USERS_FILE, all);
      return sendJson(res, rec.linkLocked ? 403 : 401, { ok: false, error: rec.linkLocked ? 'link_locked' : 'link_invalid', left: Math.max(0, LINK_MAX_FAILS - rec.linkFails) });
    }
    rec.linkFails = 0;
    rec.firebaseUid = uid;
    rec.created = rec.created || Date.now();
    delete rec.hash;
    delete rec.salt;
    delete rec.invite;
    delete rec.firebaseLink;
    all[name] = rec;
    writeJson(USERS_FILE, all);
    // الربط ينجح بالإنترنت، فنعطي جلسة الخادم مباشرة ليستمر العمل لاحقاً دون إنترنت
    const linked = newSession(name, uid);
    return sendJson(res, 200, { ok: true, user: name, uid, token: linked.token, exp: linked.exp });
  }

  // إعداد Firebase للويب (apiKey وprojectId...): بيانات عامة بطبيعتها (تظهر في أي صفحة تستخدم Firebase)،
  // يضبطها المدير من برنامج الإدارة، فيستطيع التطبيق المفتوح من الخادم تسجيل الدخول دون لصقها على كل جهاز.
  if (pathname === '/api/firebase-config' && req.method === 'GET') {
    const config = readJson(FIREBASE_WEB_FILE, null);
    return config ? sendJson(res, 200, { ok: true, config }) : sendJson(res, 404, { ok: false, error: 'not_configured' });
  }

  // مبادلة هوية Firebase بجلسة خادم طويلة (30 يوماً): الدخول الأول يحتاج الإنترنت، ثم يعمل التطبيق على
  // الشبكة الداخلية دونه. يجددها التطبيق كلما توفر الإنترنت؛ previous (اختياري) هي الجلسة القديمة فتُلغى.
  if (pathname === '/api/session' && req.method === 'POST') {
    let claims;
    try { claims = await verifyFirebaseClaims(firebaseBearer(req)); }
    catch { return sendJson(res, 401, { ok: false, error: 'unauthorized' }); }
    const uid = claims.sub;
    const body = await readBody(req, 4 * 1024);
    let found = Object.entries(users()).find(([, r]) => r.firebaseUid === uid);
    // المدير (مسؤول القسم) يدخل بحساب Gmail المكتوب في برنامج الإدارة، فيُربط تلقائياً دون رمز.
    // غيره يبقى غير مربوط حتى يكتب رمز الربط في التطبيق (الإعدادات ← الشبكة).
    if (!found) {
      const managerEmail = String(orgSettings().managerEmail || '').trim().toLowerCase();
      const email = String(claims.email || '').trim().toLowerCase();
      if (!managerEmail || email !== managerEmail) return sendJson(res, 401, { ok: false, error: 'firebase_unlinked' });
      const all = users();
      let name = Object.keys(all).find((u) => all[u].role === 'manager' && String(all[u].email || '').toLowerCase() === email);
      if (!name) {
        const base = (email.split('@')[0] || '').replace(/[^a-z0-9._-]/g, '').slice(0, 28);
        name = base.length >= 2 ? base : 'manager';
        for (let i = 2; all[name]; i++) name = `${base.length >= 2 ? base : 'manager'}${i}`;
        all[name] = { created: Date.now(), name: email, role: 'manager', node: '', email };
      }
      // حساب Firebase جديد للبريد نفسه (أُعيد إنشاؤه): نربط الهوية الجديدة
      if (all[name].firebaseUid && all[name].firebaseUid !== uid) unlinkFirebase(all, name);
      all[name].firebaseUid = uid;
      writeJson(USERS_FILE, all);
      found = [name, all[name]];
    }
    const [name, rec] = found;
    if (rec.disabled) return sendJson(res, 403, { ok: false, error: 'account_disabled' });
    const previous = String(body.previous || '');
    if (/^[0-9a-f]{64}$/.test(previous)) {
      const key = tokenKey(previous);
      if (sessions.get(key)?.user === name) sessions.delete(key);
    }
    const created = newSession(name, uid);
    return sendJson(res, 200, { ok: true, token: created.token, exp: created.exp, user: name, uid });
  }

  // تسجيل الدخول: كلمة المرور تُرسل لأول مرة عبر الشبكة المحلية (HTTP). الحل الكامل HTTPS في الخطوة التالية.
  if (pathname === '/api/login' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const pass = String(body.password || '');
    const f = failures.get(name);
    if (f && f.until > Date.now()) return sendJson(res, 429, { ok: false, error: 'locked' });
    const rec = users()[name];
    if (!rec || rec.disabled || rec.firebaseUid || !pass || !checkPassword(pass, rec)) {
      const expired = f && f.until > 0 && f.until <= Date.now(); // انتهى القفل: نبدأ العدّ من جديد
      const n = (f && !expired ? f.n : 0) + 1;
      failures.set(name, { n, until: n >= 8 ? Date.now() + LOCK_MS : 0 });
      return sendJson(res, 401, { ok: false, error: 'bad credentials' });
    }
    failures.delete(name);
    const legacy = newSession(name);
    return sendJson(res, 200, { ok: true, token: legacy.token, exp: legacy.exp, user: name });
  }

  // تفعيل الحساب: المنتسب يكتب اسمه ورمز التفعيل (لمرة واحدة) ثم يختار كلمة سره بنفسه
  if (pathname === '/api/activate' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const code = String(body.code || '').trim().toUpperCase();
    const pass = String(body.password || '');
    const fkey = `act:${name}`;
    const f = failures.get(fkey);
    if (f && f.until > Date.now()) return sendJson(res, 429, { ok: false, error: 'locked' });
    const all = users();
    const rec = all[name];
    const pending = rec && rec.invite;
    if (rec && rec.firebaseUid) return sendJson(res, 409, { ok: false, error: 'حساب Firebase مرتبط بالفعل' });
    const valid = pending && !rec.disabled && pending.exp > Date.now() && checkPassword(code, pending.code) && pass.length >= 6;
    if (!valid) {
      const expired = f && f.until > 0 && f.until <= Date.now();
      const n = (f && !expired ? f.n : 0) + 1;
      failures.set(fkey, { n, until: n >= 8 ? Date.now() + LOCK_MS : 0 });
      return sendJson(res, 401, { ok: false, error: 'bad activation' });
    }
    failures.delete(fkey);
    // التفعيل يضيف كلمة السر فقط، ويُبقي الاسم والدور والمكان كما أنشأها المدير
    const { invite, ...kept } = rec;
    all[name] = { ...kept, ...hashPassword(pass), created: rec.created || Date.now() };
    writeJson(USERS_FILE, all);
    return sendJson(res, 200, { ok: true, user: name });
  }

  if (pathname === '/api/logout' && req.method === 'POST') {
    const m = /^Bearer ([0-9a-f]{64})$/.exec(req.headers.authorization || '');
    if (m && sessions.delete(tokenKey(m[1]))) saveSessions();
    return sendJson(res, 200, { ok: true });
  }

  const authUser = await userFromAuth(req);
  if (!authUser) return sendJson(res, 401, { ok: false, error: 'unauthorized' });
  if (authUser.unlinked) return sendJson(res, 401, { ok: false, error: 'firebase_unlinked' });
  if (authUser.disabled) return sendJson(res, 403, { ok: false, error: 'account_disabled' });
  const user = authUser.username;

  // الهيكل (الكرات والأعضاء وأماكنهم): يقرأه كل حساب مسجّل، ويكتبه المدير فقط
  if (pathname === '/api/structure' && req.method === 'GET') {
    if (!devCan(roleOf(user), 'structure')) return sendJson(res, 403, { ok: false, error: 'لم يسمح المدير للمطوّر برؤية الهيكل' });
    let data = null;
    try { data = JSON.parse(fs.readFileSync(STRUCTURE_FILE, 'utf8')); } catch { /* لا هيكل بعد */ }
    return sendJson(res, 200, { ok: true, structure: data });
  }
  if (pathname === '/api/structure' && req.method === 'PUT') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'الهيكل يعدّله المدير فقط' });
    const body = await readBody(req, MAX_STRUCTURE);
    const st = body.structure;
    if (!st || !Array.isArray(st.nodes) || typeof st.people !== 'object') return sendJson(res, 400, { ok: false, error: 'شكل الهيكل غير صحيح' });
    if (!st.nodes.some((n) => n && n.id === 'root')) return sendJson(res, 400, { ok: false, error: 'الهيكل يحتاج الكرة الجذر' });
    fs.mkdirSync(DATA, { recursive: true });
    fs.writeFileSync(`${STRUCTURE_FILE}.tmp`, JSON.stringify({ ...st, savedAt: Date.now(), savedBy: user }));
    fs.renameSync(`${STRUCTURE_FILE}.tmp`, STRUCTURE_FILE);
    return sendJson(res, 200, { ok: true, savedAt: Date.now() });
  }

  // صندوق المزامنة: كل عملية بمعرّف فريد، تُطبَّق مرة واحدة فقط، ويؤكد الخادم استلامها
  if (pathname === '/api/sync' && req.method === 'POST') {
    if (roleOf(user) === 'developer') return sendJson(res, 403, { ok: false, error: 'حساب المطوّر للقراءة فقط' });
    const body = await readBody(req, MAX_SYNC);
    const ops = Array.isArray(body.ops) ? body.ops.slice(0, 200) : [];
    const applied = readJson(APPLIED_FILE, []);
    const seen = new Set(applied);
    const acked = [];
    let pointsState = null;
    let pointsDirty = false;
    for (const op of ops) {
      if (!op || typeof op.id !== 'string' || op.id.length > 80) continue;
      if (seen.has(op.id)) { acked.push(op.id); continue; }
      if (op.kind === 'structure') {
        if (roleOf(user) !== 'manager') continue; // لا تُقبل إلا من المدير، فتبقى العملية غير مؤكدة
        const st = op.data;
        if (!st || !Array.isArray(st.nodes) || typeof st.people !== 'object' || !st.nodes.some((n) => n && n.id === 'root')) continue;
        let cur = null;
        try { cur = JSON.parse(fs.readFileSync(STRUCTURE_FILE, 'utf8')); } catch { /* لا هيكل بعد */ }
        // الأحدث يفوز: لا نكتب فوق تعديل أحدث منه
        if (cur && cur.savedAt && Number(op.at) && Number(op.at) < cur.savedAt) { seen.add(op.id); applied.push(op.id); acked.push(op.id); continue; }
        fs.mkdirSync(DATA, { recursive: true });
        fs.writeFileSync(`${STRUCTURE_FILE}.tmp`, JSON.stringify({ ...st, savedAt: Number(op.at) || Date.now(), savedBy: authUser.uid || user }));
        fs.renameSync(`${STRUCTURE_FILE}.tmp`, STRUCTURE_FILE);
      } else if (['point', 'pointDel', 'pointsMeta', 'pointsImport'].includes(op.kind)) {
        if (roleOf(user) !== 'manager') continue; // النقاط للمدير فقط
        pointsState = pointsState || readPoints();
        if (!applyPointsOp(pointsState, op)) continue;
        pointsDirty = true;
      } else {
        continue; // أنواع أخرى تُضاف في المراحل التالية
      }
      seen.add(op.id); applied.push(op.id); acked.push(op.id);
    }
    // النقاط تُكتب قبل تسجيل العمليات مطبّقة: إن فشلت الكتابة تُعاد العمليات لاحقاً
    if (pointsDirty) writeJson(POINTS_FILE, { ...pointsState, savedAt: Date.now() });
    writeJson(APPLIED_FILE, applied.slice(-MAX_APPLIED));
    return sendJson(res, 200, { ok: true, acked });
  }

  // ما يراه المطوّر (A113)
  if (pathname === '/api/dev-perms' && req.method === 'GET') {
    const r = roleOf(user);
    if (r !== 'manager' && r !== 'developer') return sendJson(res, 403, { ok: false, error: 'للمدير والمطوّر فقط' });
    return sendJson(res, 200, { ok: true, ...devPerms(), privateChats: false });
  }
  if (pathname === '/api/dev-perms' && req.method === 'PUT') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'صلاحيات المطوّر يقررها المدير فقط' });
    const body = await readBody(req);
    if (body.mode !== 'full' && body.mode !== 'custom') return sendJson(res, 400, { ok: false, error: 'الوضع يجب أن يكون full أو custom' });
    const items = {};
    for (const k of DEV_ITEMS) items[k] = !!(body.items || {})[k];
    writeJson(DEV_PERMS_FILE, { mode: body.mode, items, at: Date.now(), by: authUser.uid || user });
    return sendJson(res, 200, { ok: true, ...devPerms() });
  }

  // النقاط والأعمال (A112): للمدير فقط، فهي مخفية عن الموظفين
  if (pathname === '/api/points' && req.method === 'GET') {
    const r = roleOf(user);
    if (r !== 'manager' && !(r === 'developer' && devCan(r, 'points'))) return sendJson(res, 403, { ok: false, error: 'للمدير فقط' });
    const p = readPoints();
    return sendJson(res, 200, { ok: true, imported: p.imported, savedAt: p.savedAt, records: Object.values(p.records), deleted: p.deleted, meta: p.meta, metaAt: p.metaAt });
  }

  // أرشيف محادثات المدير (للمدير وحده): رفع ما تغيّر على جهاز، وسحب ما تغيّر منذ آخر مرة (since = رقم تسلسلي)
  if (pathname === '/api/messages' && req.method === 'POST') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'للمدير فقط' });
    const body = await readBody(req, MAX_MSG_BODY);
    const state = readMsgs();
    const acked = [];
    for (const m of Array.isArray(body.msgs) ? body.msgs.slice(0, 300) : []) if (applyMsg(state, m)) acked.push(String(m.mid || m.id));
    const ackedDel = [];
    for (const d of Array.isArray(body.dels) ? body.dels.slice(0, 1000) : []) if (applyMsgDel(state, d)) ackedDel.push(String(d.id));
    if (acked.length || ackedDel.length) writeJson(MSGS_FILE, state);
    return sendJson(res, 200, { ok: true, acked, ackedDel, seq: state.seq });
  }
  if (pathname === '/api/messages' && req.method === 'GET') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'للمدير فقط' });
    const query = new URL(req.url, "http://x").searchParams;
    const since = Number(query.get("since")) || 0;
    const state = readMsgs();
    const LIMIT = 500;
    const changed = Object.values(state.records).filter((r) => r._seq > since).sort((a, b) => a._seq - b._seq);
    const dels = Object.entries(state.deleted).filter(([, d]) => d._seq > since).map(([id, d]) => ({ id, at: d.at, _seq: d._seq }));
    const all = [...changed.map((r) => ({ t: 'r', s: r._seq, r })), ...dels.map((d) => ({ t: 'd', s: d._seq, d }))].sort((a, b) => a.s - b.s);
    const page = all.slice(0, LIMIT);
    return sendJson(res, 200, {
      ok: true,
      records: page.filter((x) => x.t === 'r').map((x) => x.r),
      deleted: page.filter((x) => x.t === 'd').map((x) => x.d),
      seq: page.length ? page[page.length - 1].s : state.seq,
      more: all.length > LIMIT,
      total: Object.keys(state.records).length,
    });
  }
  if (pathname === '/api/messages/image' && req.method === 'GET') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'للمدير فقط' });
    const mid = String(new URL(req.url, "http://x").searchParams.get("id") || "");
    if (!MSG_ID.test(mid)) return sendJson(res, 400, { ok: false, error: 'bad id' });
    try { return sendJson(res, 200, { ok: true, image: fs.readFileSync(msgImageFile(mid), 'utf8') }); }
    catch { return sendJson(res, 404, { ok: false, error: 'not found' }); }
  }

  // كروبات الأقسام: المدير ينشر أعضاءها من هيكله، وكل حساب يقرأ ما هو عضو فيه
  if (pathname === '/api/rooms' && req.method === 'PUT') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'الكروبات ينشرها المدير فقط' });
    const body = await readBody(req, MAX_STRUCTURE);
    if (!body.rooms || typeof body.rooms !== 'object') return sendJson(res, 400, { ok: false, error: 'rooms مطلوب' });
    const out = {};
    for (const [id, r] of Object.entries(body.rooms).slice(0, MAX_ROOMS)) {
      if (!ROOM_ID.test(id) || !id.startsWith('n_') || !r || typeof r !== 'object') continue;
      out[id] = {
        name: String(r.name || '').slice(0, 60), color: /^#[0-9a-fA-F]{6}$/.test(String(r.color)) ? r.color : '#c084fc',
        kind: String(r.kind || 'custom').slice(0, 20),
        members: (Array.isArray(r.members) ? r.members : []).map(String).filter((u) => /^[A-Za-z0-9_-]{1,128}$/.test(u)).slice(0, 500),
      };
    }
    writeJson(ROOMS_FILE, { ...readRooms(), rooms: out, at: Date.now() });
    return sendJson(res, 200, { ok: true, count: Object.keys(out).length });
  }
  if (pathname === '/api/rooms' && req.method === 'GET') {
    const role = roleOf(user);
    if (!devCan(role, 'rooms')) return sendJson(res, 403, { ok: false, error: 'لم يسمح المدير للمطوّر برؤية الكروبات' });
    const st = readRooms();
    const who = { uid: authUser.uid || '', role };
    const rooms = {};
    for (const [id, r] of Object.entries(st.rooms)) {
      if (role === 'manager' || role === 'developer' || (r.members || []).includes(who.uid)) rooms[id] = r;
    }
    // المحادثات الداخلية: ما أنا عضو فيه، وما دُعيت إليه (المطوّر لا يرى المحادثات الخاصة أبداً)
    const chats = {}, invites = {};
    if (role !== 'developer' && who.uid) {
      for (const [id, c] of Object.entries(st.chats)) {
        if ((c.members || []).includes(who.uid)) chats[id] = c;
        else if ((c.invited || []).includes(who.uid)) invites[id] = c;
      }
    }
    return sendJson(res, 200, { ok: true, rooms, chats, invites, at: st.at });
  }
  // محادثة داخلية: ينشئها أي عضو مربوط ويعدّلها صاحبها؛ الأعضاء والمدعوون حسابات مربوطة فعّالة فقط
  if (pathname === '/api/chats' && req.method === 'POST') {
    const role = roleOf(user);
    if (role === 'developer' || !authUser.uid) return sendJson(res, 403, { ok: false, error: 'غير مسموح' });
    const body = await readBody(req);
    const st = readRooms();
    const linked = new Set(Object.values(users()).filter((r) => r.firebaseUid && !r.disabled && r.role !== 'developer').map((r) => r.firebaseUid));
    let id = String(body.id || '');
    const cur = id ? st.chats[id] : null;
    if (id && !/^l_[A-Za-z0-9_-]{1,100}$/.test(id)) return sendJson(res, 400, { ok: false, error: 'معرّف غير صالح' });
    if (cur && cur.owner !== authUser.uid) return sendJson(res, 403, { ok: false, error: 'يعدّلها صاحبها فقط' });
    if (!id) id = `l_${crypto.randomBytes(8).toString('hex')}`;
    const name = String(body.name || '').trim().slice(0, 60);
    if (!name) return sendJson(res, 400, { ok: false, error: 'اكتب اسم المجموعة.' });
    const pick = (arr) => [...new Set((Array.isArray(arr) ? arr : []).map(String))].filter((u) => UID_RE.test(u) && u !== authUser.uid && linked.has(u));
    const members = [authUser.uid, ...pick(body.members)].slice(0, 200);
    const invited = pick(body.invited).filter((u) => !members.includes(u)).slice(0, 50);
    st.chats[id] = {
      name, color: /^#[0-9a-fA-F]{6}$/.test(String(body.color)) ? body.color : '#c084fc', kind: 'chat',
      owner: authUser.uid, members, invited, enrich: body.enrich === true, at: Date.now(),
    };
    writeJson(ROOMS_FILE, st);
    return sendJson(res, 200, { ok: true, id, chat: st.chats[id] });
  }
  if (pathname === '/api/chats/delete' && req.method === 'POST') {
    const body = await readBody(req);
    const st = readRooms();
    const c = st.chats[String(body.id || '')];
    if (!c) return sendJson(res, 404, { ok: false, error: 'حُذفت هذه المجموعة.' });
    if (c.owner !== authUser.uid) return sendJson(res, 403, { ok: false, error: 'يحذفها صاحبها فقط' });
    delete st.chats[String(body.id)];
    writeJson(ROOMS_FILE, st);
    return sendJson(res, 200, { ok: true });
  }
  // الانضمام أو الرفض أو المغادرة: كلٌ يغيّر نفسه فقط
  if (pathname === '/api/chats/self' && req.method === 'POST') {
    const body = await readBody(req);
    const st = readRooms();
    const c = st.chats[String(body.id || '')];
    if (!c || !authUser.uid) return sendJson(res, 404, { ok: false, error: 'حُذفت هذه المجموعة.' });
    const join = body.join === true;
    if (join && !(c.invited || []).includes(authUser.uid) && !(c.members || []).includes(authUser.uid)) return sendJson(res, 403, { ok: false, error: 'لم تُدعَ إلى هذه المجموعة' });
    c.members = (c.members || []).filter((u) => u !== authUser.uid);
    if (join) c.members.push(authUser.uid);
    c.invited = (c.invited || []).filter((u) => u !== authUser.uid);
    c.at = Date.now();
    writeJson(ROOMS_FILE, st);
    return sendJson(res, 200, { ok: true });
  }
  // رسائل كروبات الأقسام: يرسلها العضو (باسمه هو)، والمدير وحده يرفع أرشيفه القديم بأسماء مرسليه الأصليين
  if (pathname === '/api/room-messages' && req.method === 'POST') {
    const role = roleOf(user);
    if (role === 'developer') return sendJson(res, 403, { ok: false, error: 'حساب المطوّر للقراءة فقط' });
    if (!authUser.uid) return sendJson(res, 403, { ok: false, error: 'الحساب غير مربوط' });
    const body = await readBody(req, MAX_ROOM_BODY);
    const roomsState = readRooms();
    const state = readRoomMsgs();
    const who = { uid: authUser.uid, role };
    const me = users()[user] || {};
    const acked = [];
    let dirty = false;
    for (const m of Array.isArray(body.msgs) ? body.msgs.slice(0, 300) : []) {
      if (!m || typeof m !== 'object') continue;
      const mid = String(m.id || '');
      const room = String(m.room || 'general');
      if (!MSG_ID.test(mid) || !ROOM_ID.test(room) || !inRoom(who, room, roomsState)) continue;
      if (state.records[mid]) { acked.push(mid); continue; } // وصلت سابقاً
      const imported = role === 'manager' && body.import === true && typeof m.from === 'string' && /^[A-Za-z0-9_-]{1,128}$/.test(m.from);
      const text = String(m.text || '').slice(0, 4000);
      const image = typeof m.image === 'string' ? m.image : '';
      if (!text && !image) continue;
      if (image.length > MAX_ROOM_IMAGE) continue;
      if (image) { fs.mkdirSync(ROOM_IMG_DIR, { recursive: true }); fs.writeFileSync(roomImageFile(mid), image); }
      const sentAt = Number(m.sentAt) || Date.now();
      state.records[mid] = {
        id: mid, room, from: imported ? m.from : authUser.uid,
        fromName: String(imported ? (m.fromName || 'عضو') : (me.name || user)).slice(0, 80),
        text, sentAt: imported ? sentAt : Math.min(sentAt, Date.now() + 60000), at: Date.now(), hasImage: !!image,
        ...(m.tag ? { tag: String(m.tag).slice(0, 60) } : {}),
        ...(m.roomName ? { roomName: String(m.roomName).slice(0, 60) } : {}),
        ...(smallJson(m.work) !== undefined ? { work: m.work } : {}),
        ...(Array.isArray(m.works) && smallJson(m.works) !== undefined ? { works: m.works } : {}),
        ...(Array.isArray(m.helpers) && smallJson(m.helpers) !== undefined ? { helpers: m.helpers } : {}),
        _seq: ++state.seq,
      };
      acked.push(mid);
      dirty = true;
    }
    if (dirty) writeJson(ROOM_MSGS_FILE, state);
    return sendJson(res, 200, { ok: true, acked, seq: state.seq });
  }
  if (pathname === '/api/room-messages' && req.method === 'GET') {
    const role = roleOf(user);
    const query = new URL(req.url, 'http://x').searchParams;
    const since = Number(query.get('since')) || 0;
    const dev = String(query.get('dev') || '').slice(0, 40);
    const roomsState = readRooms();
    const state = readRoomMsgs();
    const who = { uid: authUser.uid || '', role };
    const LIMIT = 300;
    const changed = Object.values(state.records).filter((r) => r._seq > since).sort((a, b) => a._seq - b._seq);
    const records = [];
    let seq = since, claimed = false;
    for (const r of changed) {
      if (records.length >= LIMIT) break;
      seq = r._seq;
      if (!inRoom(who, r.room, roomsState)) continue;
      // أجهزة المدير: أول جهاز يستلم الرسالة يقيّمها (النقاط وعقل المؤسسة)، والباقي تعرضها فقط
      let first;
      if (role === 'manager' && dev) {
        if (!r.claim) { r.claim = dev; claimed = true; }
        first = r.claim === dev;
      }
      const { claim, _seq, ...out } = r;
      records.push(first === undefined ? out : { ...out, first });
    }
    if (claimed) writeJson(ROOM_MSGS_FILE, state);
    const more = changed.length && seq < changed[changed.length - 1]._seq;
    return sendJson(res, 200, { ok: true, records, seq: more ? seq : Math.max(seq, state.seq), more: !!more, roomsAt: roomsState.at });
  }
  if (pathname === '/api/room-messages/image' && req.method === 'GET') {
    const mid = String(new URL(req.url, 'http://x').searchParams.get('id') || '');
    if (!MSG_ID.test(mid)) return sendJson(res, 400, { ok: false, error: 'bad id' });
    const rec = readRoomMsgs().records[mid];
    if (!rec || !inRoom({ uid: authUser.uid || '', role: roleOf(user) }, rec.room, readRooms())) return sendJson(res, 404, { ok: false, error: 'not found' });
    try { return sendJson(res, 200, { ok: true, image: fs.readFileSync(roomImageFile(mid), 'utf8') }); }
    catch { return sendJson(res, 404, { ok: false, error: 'not found' }); }
  }

  // الأعضاء: من لهم حسابات على الخادم وأدوارهم ومكانهم
  if (pathname === '/api/members' && req.method === 'GET') {
    if (!devCan(roleOf(user), 'members')) return sendJson(res, 403, { ok: false, error: 'لم يسمح المدير للمطوّر برؤية المنتسبين' });
    const all = users();
    // المدير يرى كل الحسابات وحالتها (ليفعّلها أو يوقفها من الكرات)؛ غيره يرى الفعّالة فقط
    if (roleOf(user) === 'manager') {
      return sendJson(res, 200, { ok: true, members: Object.entries(all).map(([u, r]) => ({
        username: u, uid: r.firebaseUid || '', name: r.name || u, role: r.role || 'member', node: r.node || '',
        linked: !!r.firebaseUid, disabled: !!r.disabled, locked: !!r.linkLocked,
      })) });
    }
    const withUid = roleOf(user) === 'developer'; // المطوّر يربط أسماء الهيكل بالحسابات
    return sendJson(res, 200, { ok: true, members: Object.entries(all)
      .filter(([, r]) => (r.hash || r.firebaseUid) && !r.disabled)
      .map(([u, r]) => ({ username: u, name: r.name || u, role: r.role || 'member', node: r.node || '', ...(withUid ? { uid: r.firebaseUid || '' } : {}) })) });
  }

  // تفعيل الحساب وإيقافه من الكرات (A111): للمدير فقط، ولا يُوقف حساب مدير. الإيقاف يُلغي جلساته فوراً.
  if (pathname === '/api/accounts/disable' && req.method === 'POST') {
    if (roleOf(user) !== 'manager') return sendJson(res, 403, { ok: false, error: 'للمدير فقط' });
    const body = await readBody(req);
    const all = users();
    const uidArg = String(body.uid || '');
    const name = uidArg ? Object.keys(all).find((u) => all[u].firebaseUid === uidArg) : String(body.username || '').trim().toLowerCase();
    const rec = name && all[name];
    if (!rec) return sendJson(res, 404, { ok: false, error: 'لا يوجد حساب على الخادم لهذه الكرة' });
    if (rec.role === 'manager') return sendJson(res, 403, { ok: false, error: 'لا يُوقف حساب المدير' });
    rec.disabled = !!body.disabled;
    writeJson(USERS_FILE, all);
    if (rec.disabled) dropSessions((x) => x.user === name);
    return sendJson(res, 200, { ok: true, username: name, disabled: rec.disabled });
  }

  if (pathname === '/api/me' && req.method === 'GET') {
    const rec = users()[user] || {};
    return sendJson(res, 200, { ok: true, user, uid: authUser.uid || '', name: rec.name || user, role: rec.role || 'member', node: rec.node || '', title: rec.title || '' });
  }

  if (pathname === '/api/tasks' && req.method === 'GET') {
    const all = allTasks();
    return sendJson(res, 200, { ok: true, tasks: all[authUser.uid || user] || all[user] || [] });
  }
  if (pathname === '/api/tasks' && req.method === 'PUT') {
    if (roleOf(user) === 'developer') return sendJson(res, 403, { ok: false, error: 'حساب المطوّر للقراءة فقط' });
    const body = await readBody(req);
    if (!Array.isArray(body.tasks)) return sendJson(res, 400, { ok: false, error: 'tasks must be an array' });
    const all = allTasks();
    const taskKey = authUser.uid || user;
    if (taskKey !== user && !Array.isArray(all[taskKey])) delete all[user];
    all[taskKey] = body.tasks.slice(0, MAX_TASKS);
    writeJson(TASKS_FILE, all);
    return sendJson(res, 200, { ok: true, count: all[taskKey].length });
  }
  return sendJson(res, 404, { ok: false, error: 'not found' });
}

// ---------- لوحة الإدارة ----------
// git بوسائط ثابتة فقط (لا نص من المتصفح يُنفَّذ)
function gitRun(args) {
  return new Promise((resolve, reject) => {
    execFile('git', args, { cwd: ROOT, timeout: 120000 }, (err, out, errOut) => {
      if (err) reject(new Error(String(errOut || err.message).slice(0, 300)));
      else resolve(String(out).trim());
    });
  });
}
function adminRec() { return readJson(ADMIN_FILE, null); }
function adminUser(req) {
  const m = /^Bearer ([0-9a-f]{64})$/.exec(req.headers.authorization || '');
  if (!m) return false;
  const exp = adminSessions.get(m[1]);
  if (!exp || exp < Date.now()) { adminSessions.delete(m[1]); return false; }
  return true;
}
function git(args) {
  return new Promise((resolve) => {
    execFile('git', args, { cwd: ROOT, timeout: 8000 }, (err, out) => resolve(err ? '' : String(out).trim()));
  });
}
function validateStructure(structure) {
  if (!structure || typeof structure !== 'object' || Array.isArray(structure) ||
      !Array.isArray(structure.nodes) || !structure.people || typeof structure.people !== 'object' ||
      Array.isArray(structure.people)) return 'شكل الهيكل غير صحيح';
  if (!structure.nodes.length || structure.nodes.length > 10000) return 'عدد كرات الهيكل غير صحيح';

  const nodes = new Map();
  for (const node of structure.nodes) {
    if (!node || typeof node !== 'object' || Array.isArray(node) ||
        typeof node.id !== 'string' || !/^[A-Za-z0-9_-]{1,80}$/.test(node.id) ||
        typeof node.name !== 'string' || !node.name.trim() || node.name.length > 120 ||
        !STRUCTURE_TYPES.has(node.type)) return 'بيانات إحدى كرات الهيكل غير صحيحة';
    if (nodes.has(node.id)) return 'معرّف كرة مكرر في الهيكل';
    nodes.set(node.id, node);
  }

  const root = nodes.get('root');
  if (!root || root.type !== 'dept' || root.parent !== null) return 'الهيكل يحتاج كرة جذر من نوع القسم';
  for (const node of nodes.values()) {
    if (node.id !== 'root' && node.parent != null && (typeof node.parent !== 'string' || !nodes.has(node.parent))) {
      return 'إحدى الكرات تشير إلى أب غير موجود';
    }
    if (node.id !== 'root' && node.type !== 'custom' && typeof node.parent !== 'string') {
      return 'كل كرة تنظيمية تحتاج أباً في الهيكل';
    }
    if (node.links !== undefined &&
        (!Array.isArray(node.links) || node.links.some((id) => typeof id !== 'string' || !nodes.has(id)))) {
      return 'إحدى روابط الكرات غير صحيحة';
    }
  }
  for (const node of nodes.values()) {
    const seen = new Set([node.id]);
    let parent = node.parent;
    while (parent != null) {
      if (seen.has(parent)) return 'يوجد تكرار دائري في فروع الهيكل';
      seen.add(parent);
      parent = nodes.get(parent)?.parent;
    }
  }
  if (Object.keys(structure.people).length > 10000) return 'عدد سجلات الموظفين في الهيكل كبير جداً';
  return '';
}
async function handleAdmin(req, res, pathname) {
  // تثبيت اللوحة كتطبيق على الكمبيوتر: بيان التطبيق وعامل خدمة بسيط (مطلوبان للتثبيت)
  if (pathname === '/admin/manifest.webmanifest' && req.method === 'GET') {
    res.writeHead(200, { 'Content-Type': 'application/manifest+json; charset=utf-8', 'Cache-Control': 'no-cache' });
    return res.end(JSON.stringify({
      name: 'لوحة إدارة عقلي الثاني', short_name: 'الإدارة', lang: 'ar', dir: 'rtl',
      start_url: '/admin', scope: '/admin', display: 'standalone',
      background_color: '#0b1020', theme_color: '#0b1020',
      icons: [
        { src: '/icons/icon-192.png', sizes: '192x192', type: 'image/png' },
        { src: '/icons/icon-512.png', sizes: '512x512', type: 'image/png' },
      ],
    }));
  }
  if (pathname === '/admin/sw.js' && req.method === 'GET') {
    res.writeHead(200, { 'Content-Type': 'text/javascript; charset=utf-8', 'Cache-Control': 'no-cache' });
    return res.end("self.addEventListener('install', () => self.skipWaiting());\nself.addEventListener('activate', (e) => e.waitUntil(self.clients.claim()));\nself.addEventListener('fetch', (e) => { if (e.request.method === 'GET') e.respondWith(fetch(e.request)); });");
  }
  if (pathname === '/admin' && req.method === 'GET') {
    res.writeHead(200, { 'Content-Type': 'text/html; charset=utf-8', 'Cache-Control': 'no-store' });
    return res.end(fs.readFileSync(ADMIN_HTML));
  }
  if (pathname === '/admin/api/login' && req.method === 'POST') {
    const body = await readBody(req);
    const rec = adminRec();
    if (!rec || !checkPassword(String(body.password || ''), rec)) {
      return sendJson(res, 401, { ok: false, error: 'bad password' });
    }
    const token = crypto.randomBytes(32).toString('hex');
    adminSessions.set(token, Date.now() + 8 * 3600 * 1000);
    return sendJson(res, 200, { ok: true, token });
  }
  if (!adminUser(req)) return sendJson(res, 401, { ok: false, error: 'unauthorized' });
  if (pathname === '/admin/api/web-updates' && req.method === 'GET') {
    const releases = readJson(WEB_RELEASES_FILE, []);
    // available: ملفات النسخة ما زالت على الخادم، فيمكن تشغيلها
    const list = (Array.isArray(releases) ? releases : []).map(({ files, ...release }) => ({
      ...release, available: webReleaseStored(release.id),
    }));
    return sendJson(res, 200, { ok: true, active: readJson(ACTIVE_WEB_FILE, null), releases: list });
  }
  // تشغيل نسخة محفوظة يختارها المدير (أحدث أو أقدم من الحالية)
  const webReleaseUse = /^\/admin\/api\/web-updates\/([a-f0-9]{32})\/use$/.exec(pathname);
  if (webReleaseUse && req.method === 'POST') {
    const id = webReleaseUse[1];
    const history = readJson(WEB_RELEASES_FILE, []);
    const release = Array.isArray(history) ? history.find((item) => item && item.id === id) : null;
    if (!release) return sendJson(res, 404, { ok: false, error: 'النسخة غير موجودة في سجل الخادم' });
    if (!webReleaseStored(id)) return sendJson(res, 410, { ok: false, error: 'ملفات هذه النسخة حُذفت من الخادم؛ ارفعها من جديد' });
    writeJson(ACTIVE_WEB_FILE, { id, version: release.version, activatedAt: Date.now() });
    return sendJson(res, 200, { ok: true, active: readJson(ACTIVE_WEB_FILE, null) });
  }
  if (pathname === '/admin/api/web-updates/start' && req.method === 'POST') {
    const body = await readBody(req, 16 * 1024);
    const version = Number(body.version);
    const fileCount = Number(body.fileCount);
    const totalBytes = Number(body.totalBytes);
    if (!Number.isSafeInteger(version) || version < 1) return sendJson(res, 400, { ok: false, error: 'إصدار الويب غير صالح؛ تحقق من رقم VERSION في sw.js' });
    if (!Number.isInteger(fileCount) || fileCount < 3 || fileCount > MAX_WEB_FILES ||
        !Number.isSafeInteger(totalBytes) || totalBytes < 4 || totalBytes > MAX_WEB_TOTAL) {
      return sendJson(res, 413, { ok: false, error: 'عدد ملفات نسخة الويب أو حجمها يتجاوز الحد المسموح' });
    }
    // يُسمح برفع أي إصدار، حتى الأقدم؛ نرفض فقط تكرار إصدار محفوظ بملفاته (يُشغَّل من القائمة بدل رفعه)
    const stored = readJson(WEB_RELEASES_FILE, []);
    const duplicate = Array.isArray(stored) && stored.find((item) => item && Number(item.version) === version && webReleaseStored(item.id));
    if (duplicate) {
      return sendJson(res, 409, { ok: false, error: 'الإصدار ' + version + ' محفوظ على الخادم؛ اختره من قائمة النسخ المحفوظة وشغّله' });
    }
    const id = crypto.randomBytes(16).toString('hex');
    const stage = path.join(WEB_STAGING_DIR, id);
    fs.mkdirSync(stage, { recursive: true });
    writeJson(path.join(stage, 'upload.json'), {
      id, version, fileCount, totalBytes,
      releaseName: String(body.releaseName || ('نسخة ويب ' + version)).trim().slice(0, 80),
      notes: String(body.notes || '').trim().slice(0, 2000),
      uploaded: {}, createdAt: Date.now(),
    });
    return sendJson(res, 201, { ok: true, uploadId: id });
  }
  const webFileUpload = /^\/admin\/api\/web-updates\/([a-f0-9]{32})\/file$/.exec(pathname);
  if (webFileUpload && req.method === 'PUT') {
    const id = webFileUpload[1];
    const stage = path.join(WEB_STAGING_DIR, id);
    const sessionFile = path.join(stage, 'upload.json');
    const session = readJson(sessionFile, null);
    if (!session || session.id !== id) return sendJson(res, 404, { ok: false, error: 'جلسة رفع نسخة الويب غير موجودة' });
    let relativePath = '';
    try {
      const encoded = String(req.headers['x-aqli-web-path'] || '');
      relativePath = Buffer.from(encoded, 'base64').toString('utf8');
      if (!encoded || Buffer.from(relativePath, 'utf8').toString('base64') !== encoded || !safeWebPath(relativePath)) throw new Error('bad path');
    } catch { req.resume(); return sendJson(res, 400, { ok: false, error: 'مسار ملف الويب غير مسموح' }); }
    if (Object.prototype.hasOwnProperty.call(session.uploaded, relativePath)) { req.resume(); return sendJson(res, 409, { ok: false, error: 'الملف مرفوع مسبقاً' }); }
    if (Object.keys(session.uploaded).length >= session.fileCount) { req.resume(); return sendJson(res, 409, { ok: false, error: 'اكتمل عدد الملفات المعلن' }); }
    const declaredSize = Number(req.headers['content-length']);
    const uploadedBytes = Object.values(session.uploaded).reduce((sum, size) => sum + Number(size || 0), 0);
    if (!Number.isSafeInteger(declaredSize) || uploadedBytes + declaredSize > session.totalBytes) {
      req.resume(); return sendJson(res, 413, { ok: false, error: 'إجمالي الملفات يتجاوز الحجم المعلن' });
    }
    const destination = path.join(stage, ...relativePath.split('/'));
    const resolved = path.resolve(destination);
    if (!resolved.startsWith(path.resolve(stage) + path.sep)) { req.resume(); return sendJson(res, 400, { ok: false, error: 'مسار الملف خارج مجلد الرفع' }); }
    const size = await saveWebFile(req, destination);
    session.uploaded[relativePath] = size;
    writeJson(sessionFile, session);
    return sendJson(res, 201, { ok: true, path: relativePath, size });
  }
  const webUploadAction = /^\/admin\/api\/web-updates\/([a-f0-9]{32})\/(activate|cancel)$/.exec(pathname);
  if (webUploadAction && webUploadAction[2] === 'cancel' && req.method === 'DELETE') {
    const stage = path.join(WEB_STAGING_DIR, webUploadAction[1]);
    fs.rmSync(stage, { recursive: true, force: true });
    return sendJson(res, 200, { ok: true });
  }
  if (webUploadAction && webUploadAction[2] === 'activate' && req.method === 'POST') {
    const id = webUploadAction[1];
    const stage = path.join(WEB_STAGING_DIR, id);
    const sessionFile = path.join(stage, 'upload.json');
    const session = readJson(sessionFile, null);
    if (!session || session.id !== id) return sendJson(res, 404, { ok: false, error: 'جلسة رفع نسخة الويب غير موجودة' });
    const uploadedPaths = Object.keys(session.uploaded || {});
    const uploadedBytes = Object.values(session.uploaded || {}).reduce((sum, size) => sum + Number(size || 0), 0);
    if (uploadedPaths.length !== session.fileCount || uploadedBytes !== session.totalBytes ||
        !uploadedPaths.includes('index.html') || !uploadedPaths.includes('sw.js') || !uploadedPaths.includes('manifest.webmanifest')) {
      return sendJson(res, 400, { ok: false, error: 'الرفع غير مكتمل أو تنقصه ملفات التطبيق الأساسية' });
    }
    const swPath = path.join(stage, 'sw.js');
    const actualVersion = parseWebVersion(fs.readFileSync(swPath, 'utf8'));
    if (actualVersion !== session.version) return sendJson(res, 400, { ok: false, error: 'رقم VERSION في sw.js لا يطابق رقم الإصدار المعلن' });

    const body = await readBody(req, 16 * 1024);
    const releaseName = String(body.releaseName || session.releaseName || ('نسخة ويب ' + actualVersion)).trim().slice(0, 80);
    const fileManifest = uploadedPaths.sort().map((relativePath) => {
      const bytes = fs.readFileSync(path.join(stage, ...relativePath.split('/')));
      return { path: relativePath, sha256: crypto.createHash('sha256').update(bytes).digest('hex') };
    });
    const release = {
      id, version: actualVersion, releaseName, notes: String(body.notes || session.notes || '').trim().slice(0, 2000),
      uploadedAt: Date.now(), fileCount: uploadedPaths.length, size: uploadedBytes,
      files: fileManifest,
    };
    fs.unlinkSync(sessionFile);
    fs.mkdirSync(WEB_RELEASES_DIR, { recursive: true });
    fs.renameSync(stage, path.join(WEB_RELEASES_DIR, id));
    writeJson(ACTIVE_WEB_FILE, { id, version: actualVersion, activatedAt: Date.now() });
    const history = readJson(WEB_RELEASES_FILE, []);
    const next = [release, ...(Array.isArray(history) ? history.filter((item) => item && item.id !== id) : [])].slice(0, MAX_WEB_RELEASES);
    writeJson(WEB_RELEASES_FILE, next);
    // نحتفظ بملفات أحدث KEEP_WEB_RELEASES نسخ؛ النسخة النشطة لا تُحذف أبداً
    const activeId = (readJson(ACTIVE_WEB_FILE, null) || {}).id;
    for (const old of next.slice(KEEP_WEB_RELEASES)) {
      if (old && /^[a-f0-9]{32}$/.test(String(old.id || '')) && old.id !== id && old.id !== activeId) {
        fs.rmSync(path.join(WEB_RELEASES_DIR, old.id), { recursive: true, force: true });
      }
    }
    return sendJson(res, 201, { ok: true, release, active: readJson(ACTIVE_WEB_FILE, null) });
  }
  if (pathname === '/admin/api/app-updates' && req.method === 'GET') {
    const releases = readJson(APP_RELEASES_FILE, { main: [], dev: [] });
    return sendJson(res, 200, {
      ok: true,
      releases: {
        main: Array.isArray(releases.main) ? releases.main : [],
        dev: Array.isArray(releases.dev) ? releases.dev : [],
      },
    });
  }
  if (pathname === '/admin/api/app-updates' && req.method === 'POST') {
    const channel = String(req.headers['x-aqli-channel'] || '');
    const releaseEncoded = String(req.headers['x-aqli-release'] || '');
    const notesEncoded = String(req.headers['x-aqli-notes'] || '');
    if (!APP_RELEASE_CHANNELS.has(channel)) return sendJson(res, 400, { ok: false, error: 'حدد قناة APK: main أو dev' });
    let releaseName, notes;
    try {
      releaseName = Buffer.from(releaseEncoded, 'base64').toString('utf8');
      notes = Buffer.from(notesEncoded, 'base64').toString('utf8');
      if (Buffer.from(releaseName, 'utf8').toString('base64') !== releaseEncoded) throw new Error('invalid release name');
      if (Buffer.from(notes, 'utf8').toString('base64') !== notesEncoded) throw new Error('invalid base64');
    } catch {
      return sendJson(res, 400, { ok: false, error: 'بيانات الإصدار غير صالحة' });
    }
    releaseName = releaseName.trim();
    if (!releaseName || releaseName.length > 80) return sendJson(res, 400, { ok: false, error: 'اسم الإصدار مطلوب وبحد أقصى 80 حرفاً' });
    if (notes.length > 2000) return sendJson(res, 400, { ok: false, error: 'ملاحظات الإصدار تتجاوز 2000 حرف' });
    if (req.headers['content-type'] !== 'application/vnd.android.package-archive') {
      return sendJson(res, 415, { ok: false, error: 'نوع الملف يجب أن يكون APK' });
    }

    fs.mkdirSync(path.join(APP_RELEASES_DIR, channel), { recursive: true });
    const id = `${Date.now()}-${crypto.randomBytes(8).toString('hex')}`;
    const filename = `${id}.apk`;
    const apkPath = path.join(APP_RELEASES_DIR, channel, filename);
    const uploaded = await saveApkUpload(req, apkPath);
    const releases = readJson(APP_RELEASES_FILE, { main: [], dev: [] });
    const channelReleases = Array.isArray(releases[channel]) ? releases[channel] : [];
    const entry = {
      id,
      channel,
      releaseName,
      notes,
      uploadedAt: Date.now(),
      size: uploaded.size,
      sha256: uploaded.sha256,
      filename,
    };
    const next = [entry, ...channelReleases].slice(0, MAX_APP_RELEASES);
    writeJson(APP_RELEASES_FILE, { ...releases, [channel]: next });
    for (const old of next.slice(KEEP_APP_APKS)) {
      if (old && /^[0-9]+-[a-f0-9]{16}\.apk$/.test(String(old.filename || ''))) {
        try { fs.unlinkSync(path.join(APP_RELEASES_DIR, channel, old.filename)); } catch (error) {
          if (error.code !== 'ENOENT') throw error;
        }
      }
    }
    return sendJson(res, 201, { ok: true, release: entry, retainedApkCount: Math.min(next.length, KEEP_APP_APKS) });
  }
  if (pathname === '/admin/api/status' && req.method === 'GET') {
    const branch = await git(['rev-parse', '--abbrev-ref', 'HEAD']);
    const commit = await git(['rev-parse', '--short', 'HEAD']);
    const ips = [];
    for (const list of Object.values(os.networkInterfaces())) {
      for (const i of list || []) if (i.family === 'IPv4' && !i.internal) ips.push(i.address);
    }
    const all = allTasks();
    return sendJson(res, 200, {
      ok: true,
      name: 'aqli-server',
      version: VERSION,
      protocol: TLS_PFX ? 'https' : 'http',
      httpsOnly: HTTPS_ONLY,
      dnsName: SERVER_DNS_NAME,
      adapterMac: SERVER_ADAPTER_MAC,
      branch: branch || 'غير معروف',
      commit: commit || '',
      port: PORT,
      httpsPort: TLS_PFX ? HTTPS_PORT : null,
      ips,
      uptimeMin: Math.floor((Date.now() - STARTED) / 60000),
      users: Object.keys(users()).length,
      tasks: Object.values(all).reduce((n, list) => n + (Array.isArray(list) ? list.length : 0), 0),
      dataDir: DATA,
    });
  }
  if (pathname === '/admin/api/structure' && req.method === 'GET') {
    return sendJson(res, 200, { ok: true, structure: readJson(STRUCTURE_FILE, null) });
  }
  if (pathname === '/admin/api/structure' && req.method === 'PUT') {
    const body = await readBody(req, MAX_STRUCTURE);
    const current = readJson(STRUCTURE_FILE, null);
    const currentVersion = Number(current?.savedAt) || 0;
    if (Number(body.expectedSavedAt) !== currentVersion) {
      return sendJson(res, 409, { ok: false, error: 'تغيّر الهيكل منذ فتحه. أعد تحميله ثم طبّق تعديلاتك.' });
    }
    const error = validateStructure(body.structure);
    if (error) return sendJson(res, 400, { ok: false, error });
    const savedAt = Math.max(Date.now(), currentVersion + 1);
    const structure = { ...body.structure, savedAt, savedBy: 'windows-admin' };
    writeJson(STRUCTURE_FILE, structure);
    return sendJson(res, 200, { ok: true, savedAt });
  }
  // ---- الحسابات ----
  if (pathname === '/admin/api/users' && req.method === 'GET') {
    const all = users();
    return sendJson(res, 200, { ok: true, users: Object.entries(all).map(([u, r]) => ({
      username: u,
      name: r.name || u,
      role: r.role || 'member',
      node: r.node || '',
      created: r.created || 0,
      active: !!(r.hash || r.firebaseUid) && !r.disabled,
      disabled: !!r.disabled,
      firebaseLinked: !!r.firebaseUid,
      pendingInvite: !!(r.invite && r.invite.exp > Date.now()),
      linkCode: r.linkCode || '',
      linkFails: r.linkFails || 0,
      linkLocked: !!r.linkLocked,
      email: r.email || '',
      inviteExp: r.invite ? r.invite.exp : 0,
    })) });
  }
  if (pathname === '/admin/api/users' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    if (!/^[a-z0-9._-]{3,30}$/.test(name)) return sendJson(res, 400, { ok: false, error: 'اسم المستخدم بالإنجليزية والأرقام (٣ إلى ٣٠ حرفاً)' });
    const all = users();
    const old = all[name];
    // الحساب المقفل بعد 10 محاولات يُنشأ من جديد بالاسم نفسه؛ غيره لا يُكتب فوقه إن كان مفعّلاً
    if (old && !old.linkLocked && (old.hash || old.firebaseUid)) return sendJson(res, 409, { ok: false, error: 'هذا الحساب موجود ومفعّل' });
    const code = newLinkCode();
    const role = ROLES.includes(body.role) ? body.role : 'member';
    const displayName = String(body.name || name).trim().slice(0, 60);
    const node = String(body.node || '').trim().slice(0, 80);
    all[name] = { created: Date.now(), name: displayName, role, node, linkCode: code, linkFails: 0 };
    writeJson(USERS_FILE, all);
    return sendJson(res, 200, { ok: true, username: name, code, permanent: true });
  }
  // تغيير رمز الربط (من خيارات التعديل): رمز يكتبه المسؤول أو رمز جديد عشوائي. يفصل أي ربط قديم،
  // فيكتب صاحبه الرمز الجديد في التطبيق. الحساب المقفل لا يُعاد فتحه: يُنشأ حساب جديد.
  if ((pathname === '/admin/api/users/link-code' || pathname === '/admin/api/users/firebase-link-code') && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const all = users();
    const rec = all[name];
    if (!rec) return sendJson(res, 404, { ok: false, error: 'الحساب غير موجود' });
    if (rec.linkLocked) return sendJson(res, 409, { ok: false, error: 'الحساب مقفل بعد 10 محاولات خاطئة. أنشئ حساباً جديداً.' });
    const wanted = String(body.code || '').trim().toUpperCase();
    if (wanted && !validLinkCode(wanted)) return sendJson(res, 400, { ok: false, error: 'رمز الربط: 6 إلى 16 حرفاً إنجليزياً كبيراً أو رقماً.' });
    const code = wanted || newLinkCode();
    unlinkFirebase(all, name);
    rec.linkCode = code;
    rec.linkFails = 0;
    delete rec.invite;
    all[name] = rec;
    writeJson(USERS_FILE, all);
    return sendJson(res, 200, { ok: true, username: name, code, permanent: true });
  }
  // بريد مسؤول القسم (المدير): يُكتب مرة في برنامج الإدارة
  if (pathname === '/admin/api/org-settings' && req.method === 'GET') {
    return sendJson(res, 200, { ok: true, managerEmail: orgSettings().managerEmail || '' });
  }
  if (pathname === '/admin/api/org-settings' && req.method === 'POST') {
    const body = await readBody(req);
    const email = String(body.managerEmail || '').trim().toLowerCase();
    if (email && !/^[^@\s]+@[^@\s]+\.[^@\s]+$/.test(email)) return sendJson(res, 400, { ok: false, error: 'اكتب بريداً صحيحاً.' });
    writeJson(ORG_FILE, { ...orgSettings(), managerEmail: email });
    return sendJson(res, 200, { ok: true, managerEmail: email });
  }
  // إلغاء ربط Firebase: يُفصل UID عن الحساب، وتعود مهامه إلى مفتاح اسم المستخدم حتى لا تضيع
  // إذا رُبط الحساب لاحقاً بهوية أخرى. بعدها يصدر المدير رمز ربط جديداً.
  if (pathname === '/admin/api/users/firebase-unlink' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const all = users();
    const rec = all[name];
    if (!rec) return sendJson(res, 404, { ok: false, error: 'الحساب غير موجود' });
    if (!rec.firebaseUid) return sendJson(res, 409, { ok: false, error: 'الحساب غير مرتبط بهوية Firebase' });
    const uid = rec.firebaseUid;
    const tasks = allTasks();
    if (Array.isArray(tasks[uid])) {
      if (!Array.isArray(tasks[name]) || tasks[name].length === 0) tasks[name] = tasks[uid];
      else tasks[`${name}.unlinked-${Date.now()}`] = tasks[uid]; // لا نكتب فوق مهام قديمة؛ نحفظ الاثنتين
      delete tasks[uid];
      writeJson(TASKS_FILE, tasks);
    }
    delete rec.firebaseUid;
    delete rec.firebaseLink;
    all[name] = rec;
    writeJson(USERS_FILE, all);
    dropSessions((s) => s.user === name); // جلسات الهوية القديمة لم تعد صالحة
    return sendJson(res, 200, { ok: true, username: name });
  }
  if (pathname === '/admin/api/firebase-config' && req.method === 'GET') {
    return sendJson(res, 200, { ok: true, config: readJson(FIREBASE_WEB_FILE, null), projectId: process.env.AQLI_PROJECT_ID || '' });
  }
  if (pathname === '/admin/api/firebase-config' && req.method === 'POST') {
    const body = await readBody(req, 16 * 1024);
    let cfg;
    try { cfg = parseFirebaseWebConfig(body.text); }
    catch (err) { return sendJson(res, 400, { ok: false, error: err.message }); }
    writeJson(FIREBASE_WEB_FILE, cfg);
    return sendJson(res, 200, { ok: true, config: cfg });
  }
  if (pathname === '/admin/api/users/role' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const all = users();
    if (!all[name]) return sendJson(res, 404, { ok: false, error: 'الحساب غير موجود' });
    if (!ROLES.includes(body.role)) return sendJson(res, 400, { ok: false, error: 'دور غير معروف' });
    all[name].role = body.role;
    if (typeof body.node === 'string') all[name].node = body.node.trim().slice(0, 80);
    writeJson(USERS_FILE, all);
    return sendJson(res, 200, { ok: true, username: name, role: all[name].role });
  }
  if (pathname === '/admin/api/users/disable' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const all = users();
    if (!all[name]) return sendJson(res, 404, { ok: false, error: 'الحساب غير موجود' });
    all[name].disabled = !!body.disabled;
    writeJson(USERS_FILE, all);
    // التعطيل يوقف كل جلسات الحساب فوراً، ولا تعود بإعادة التفعيل: يدخل صاحبه من جديد
    if (all[name].disabled) dropSessions((s) => s.user === name);
    return sendJson(res, 200, { ok: true, username: name, disabled: all[name].disabled });
  }

  // ---- النسخ الاحتياطي ----
  const backupDir = () => process.env.AQLI_BACKUPS || path.join(os.homedir(), 'Documents', 'aqli-backups');
  if (pathname === '/admin/api/backups' && req.method === 'GET') {
    const dir = backupDir();
    let list = [];
    try { list = fs.readdirSync(dir, { withFileTypes: true }).filter((d) => d.isDirectory()).map((d) => d.name).sort().reverse().slice(0, 10); } catch { /* لا مجلد بعد */ }
    return sendJson(res, 200, { ok: true, dest: dir, list });
  }
  if (pathname === '/admin/api/backup' && req.method === 'POST') {
    if (process.platform !== 'win32') return sendJson(res, 400, { ok: false, error: 'النسخ من اللوحة متاح على Windows فقط' });
    const script = path.join(__dirname, 'backup.ps1');
    const out = await new Promise((resolve) => {
      execFile('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', script],
        { env: { ...process.env, AQLI_DATA: DATA }, timeout: 120000 },
        (err, stdout, stderr) => resolve(err ? { ok: false, text: String(stderr || err.message) } : { ok: true, text: String(stdout).trim() }));
    });
    return sendJson(res, out.ok ? 200 : 500, { ok: out.ok, message: out.text });
  }

  // ---- التحديث من GitHub (يسحب الكمبيوتر فقط، والهواتف لا تحتاج إنترنتاً) ----
  if (pathname === '/admin/api/updates' && req.method === 'GET') {
    const branch = await gitRun(['rev-parse', '--abbrev-ref', 'HEAD']).catch(() => '');
    const commit = await gitRun(['rev-parse', '--short', 'HEAD']).catch(() => '');
    const dirty = (await gitRun(['status', '--porcelain']).catch(() => '')) !== '';
    await gitRun(['fetch', '--quiet', 'origin']).catch(() => {}); // قد لا يوجد إنترنت، فنعرض ما نعرفه
    const behind = UPDATE_BRANCHES.includes(branch)
      ? await gitRun(['rev-list', '--count', `HEAD..origin/${branch}`]).catch(() => '') : '';
    const last = readJson(UPDATE_FILE, null);
    return sendJson(res, 200, { ok: true, branch, commit, dirty, behind: Number(behind) || 0, branches: UPDATE_BRANCHES, lastUpdate: last });
  }
  if (pathname === '/admin/api/update' && req.method === 'POST') {
    const body = await readBody(req);
    const branch = String(body.branch || '');
    if (!UPDATE_BRANCHES.includes(branch)) return sendJson(res, 400, { ok: false, error: 'الفرع يجب أن يكون main أو dev' });
    if (String(body.confirm || '') !== branch) return sendJson(res, 400, { ok: false, error: `اكتب اسم الفرع «${branch}» للتأكيد` });
    if ((await gitRun(['status', '--porcelain']).catch(() => 'x')) !== '') return sendJson(res, 409, { ok: false, error: 'توجد تعديلات محلية على الكمبيوتر، لن يُحدَّث الخادم حتى تُراجع' });
    const prev = await gitRun(['rev-parse', 'HEAD']);
    // نسخة احتياطية قبل أي تغيير (على ويندوز)
    let backup = 'لا نسخ على هذا النظام';
    if (process.platform === 'win32') {
      backup = await new Promise((resolve) => execFile('powershell.exe', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', path.join(__dirname, 'backup.ps1')],
        { env: { ...process.env, AQLI_DATA: DATA }, timeout: 120000 }, (err, out) => resolve(err ? 'فشل النسخ: ' + String(err.message).slice(0, 120) : String(out).trim())));
    }
    await gitRun(['fetch', '--quiet', 'origin']);
    await gitRun(['checkout', '-B', branch, `origin/${branch}`]);
    const now = await gitRun(['rev-parse', 'HEAD']);
    fs.mkdirSync(DATA, { recursive: true });
    writeJson(UPDATE_FILE, { prev, branch, at: Date.now(), backup });
    sendJson(res, 200, { ok: true, from: prev.slice(0, 7), to: now.slice(0, 7), branch, backup, restarting: true });
    setTimeout(() => process.exit(3), 800); // الخروج بكود غير صفري: مهمة الجدولة تعيد التشغيل تلقائياً
    return;
  }
  if (pathname === '/admin/api/rollback' && req.method === 'POST') {
    const last = readJson(UPDATE_FILE, null);
    if (!last || !last.prev) return sendJson(res, 404, { ok: false, error: 'لا توجد نقطة رجوع' });
    await gitRun(['checkout', '-B', last.branch, last.prev]);
    sendJson(res, 200, { ok: true, restoredTo: last.prev.slice(0, 7), restarting: true });
    setTimeout(() => process.exit(3), 800);
    return;
  }

  return sendJson(res, 404, { ok: false, error: 'not found' });
}

// ---------- الخادم ----------
const handler = async (req, res) => {
  const url = new URL(req.url, 'http://x');

  if (url.pathname === '/api/web-updates/latest' && req.method === 'GET') {
    const active = readJson(ACTIVE_WEB_FILE, null);
    const releases = readJson(WEB_RELEASES_FILE, []);
    const release = active && Array.isArray(releases) ? releases.find((item) => item && item.id === active.id) : null;
    if (!release || !Array.isArray(release.files)) return sendJson(res, 404, { ok: false, error: 'لا توجد نسخة متصفح مفعلة على الخادم' });
    return sendJson(res, 200, {
      ok: true,
      version: String(release.version),
      releaseName: release.releaseName,
      notes: release.notes,
      downloadBase: `/api/web-updates/releases/${release.id}/`,
      files: release.files,
    });
  }
  const webReleaseFile = /^\/api\/web-updates\/releases\/([a-f0-9]{32})\/(.+)$/.exec(url.pathname);
  if (webReleaseFile && (req.method === 'GET' || req.method === 'HEAD')) {
    let relativePath;
    try { relativePath = decodeURIComponent(webReleaseFile[2]); } catch { res.writeHead(400); res.end(); return; }
    const [, id] = webReleaseFile;
    const releases = readJson(WEB_RELEASES_FILE, []);
    const release = Array.isArray(releases) ? releases.find((item) => item && item.id === id) : null;
    const listed = release && Array.isArray(release.files) && release.files.some((item) => item && item.path === relativePath);
    if (!listed || !safeWebPath(relativePath)) { res.writeHead(404); res.end('not found'); return; }
    const root = path.resolve(WEB_RELEASES_DIR, id);
    const file = path.resolve(root, ...relativePath.split('/'));
    if (!file.startsWith(root + path.sep) || !fs.existsSync(file) || !fs.statSync(file).isFile()) { res.writeHead(404); res.end('not found'); return; }
    res.writeHead(200, {
      'Content-Type': TYPES[path.extname(file)] || 'application/octet-stream',
      'Content-Length': fs.statSync(file).size,
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
    });
    if (req.method === 'HEAD') return res.end();
    return fs.createReadStream(file).pipe(res);
  }

  const latestAppRelease = /^\/api\/app-updates\/(main|dev)\/latest$/.exec(url.pathname);
  if (latestAppRelease && req.method === 'GET') {
    const channel = latestAppRelease[1];
    const releases = readJson(APP_RELEASES_FILE, {});
    const latest = Array.isArray(releases[channel]) ? releases[channel][0] : null;
    if (!latest || !/^[0-9]+-[a-f0-9]{16}\.apk$/.test(String(latest.filename || ''))) {
      return sendJson(res, 404, { ok: false, error: 'لا يوجد تحديث APK لهذه القناة' });
    }
    const apkPath = path.join(APP_RELEASES_DIR, channel, latest.filename);
    if (!fs.existsSync(apkPath)) return sendJson(res, 404, { ok: false, error: 'ملف APK غير متاح على الخادم' });
    return sendJson(res, 200, {
      ok: true,
      channel,
      releaseName: latest.releaseName,
      notes: latest.notes,
      uploadedAt: latest.uploadedAt,
      size: latest.size,
      sha256: latest.sha256,
      downloadUrl: `/api/app-updates/${channel}/${latest.id}.apk`,
    });
  }
  const appReleaseApk = /^\/api\/app-updates\/(main|dev)\/([0-9]+-[a-f0-9]{16})\.apk$/.exec(url.pathname);
  if (appReleaseApk && req.method === 'GET') {
    const [, channel, id] = appReleaseApk;
    const releases = readJson(APP_RELEASES_FILE, {});
    const release = Array.isArray(releases[channel])
      ? releases[channel].find((item) => item.id === id && item.filename === `${id}.apk`)
      : null;
    if (!release) return sendJson(res, 404, { ok: false, error: 'نسخة APK غير موجودة أو انتهت مدة الاحتفاظ بها' });
    const apkPath = path.join(APP_RELEASES_DIR, channel, release.filename);
    if (!fs.existsSync(apkPath)) return sendJson(res, 404, { ok: false, error: 'ملف APK غير متاح على الخادم' });
    res.writeHead(200, {
      'Content-Type': 'application/vnd.android.package-archive',
      'Content-Length': release.size,
      'Content-Disposition': `attachment; filename="aqli-${channel}-${id}.apk"`,
      'Cache-Control': 'no-store',
      'X-Content-Type-Options': 'nosniff',
    });
    const stream = fs.createReadStream(apkPath);
    stream.on('error', () => { if (!res.headersSent) sendJson(res, 500, { ok: false, error: 'تعذر قراءة ملف APK' }); else res.destroy(); });
    return stream.pipe(res);
  }

  // ---- لوحة الإدارة: من الكمبيوتر نفسه فقط ----
  if (url.pathname === '/admin' || url.pathname.startsWith('/admin/')) {
    if (!LOCAL.has(req.socket.remoteAddress)) { res.writeHead(403); res.end('forbidden'); return; }
    try { return await handleAdmin(req, res, url.pathname); }
    catch (err) { return sendJson(res, err.status || 500, { ok: false, error: err.status ? err.message : 'server error' }); }
  }

  if (url.pathname.startsWith('/api/')) {
    res.setHeader('Access-Control-Allow-Origin', '*');
    res.setHeader('Access-Control-Allow-Methods', 'GET, POST, PUT, OPTIONS');
    res.setHeader('Access-Control-Allow-Headers', 'Authorization, Content-Type');
    res.setHeader('Access-Control-Max-Age', '600');
    if (req.method === 'OPTIONS') { res.writeHead(204); return res.end(); }
    try { return await handleApi(req, res, url.pathname); }
    catch (err) { return sendJson(res, err.status || 500, { ok: false, error: err.status ? err.message : 'server error' }); }
  }

  // فحص الاتصال: يعيد هوية الخادم وإصدار التطبيق
  if (url.pathname === '/health') {
    res.writeHead(200, { 'Content-Type': 'application/json; charset=utf-8', 'Access-Control-Allow-Origin': '*', 'Cache-Control': 'no-store' });
    res.end(JSON.stringify({ ok: true, name: 'aqli-server', version: VERSION, time: Date.now() }));
    return;
  }

  // الملفات الثابتة فقط، ولا خروج من مجلد المشروع
  if (req.method !== 'GET' && req.method !== 'HEAD') { res.writeHead(405); res.end(); return; }
  let rel = decodeURIComponent(url.pathname);
  if (rel.endsWith('/')) rel += 'index.html';
  let file = path.normalize(path.join(ROOT, rel));
  if (!file.startsWith(ROOT + path.sep) && file !== ROOT) { res.writeHead(403); res.end('forbidden'); return; }
  // لا نعرض ملفات الخادم أو بياناته أو الإعدادات الحساسة
  if (rel.startsWith('/.') || rel.startsWith('/server/') || rel.startsWith('/firebase/') || rel.startsWith('/.github')) { res.writeHead(404); res.end('not found'); return; }

  const activeWeb = readJson(ACTIVE_WEB_FILE, null);
  if (activeWeb && /^[a-f0-9]{32}$/.test(String(activeWeb.id || ''))) {
    const activeRoot = path.join(WEB_RELEASES_DIR, activeWeb.id);
    const activeCandidate = path.resolve(activeRoot, rel.replace(/^[/\\]+/, ''));
    if (!activeCandidate.startsWith(path.resolve(activeRoot) + path.sep)) { res.writeHead(403); res.end('forbidden'); return; }
    if (!fs.existsSync(activeCandidate) || !fs.statSync(activeCandidate).isFile()) { res.writeHead(404); res.end('not found'); return; }
    file = activeCandidate;
  }

  fs.readFile(file, (err, data) => {
    if (err) { res.writeHead(404); res.end('not found'); return; }
    res.writeHead(200, { 'Content-Type': TYPES[path.extname(file)] || 'application/octet-stream', 'Cache-Control': 'no-cache' });
    res.end(req.method === 'HEAD' ? undefined : data);
  });
};
const server = http.createServer(handler);
// HTTPS اختياري: يُفعَّل بمتغير AQLI_PFX (ملف الشهادة) وAQLI_PFX_PASS (كلمة سره)
const tlsServer = TLS_PFX ? https.createServer({ pfx: fs.readFileSync(TLS_PFX), passphrase: process.env.AQLI_PFX_PASS || '' }, handler) : null;
if (HTTPS_ONLY && !tlsServer) {
  console.error('AQLI_HTTPS_ONLY يتطلب شهادة صالحة في AQLI_PFX.');
  process.exit(1);
}

// أمر إنشاء الحساب من الطرفية (لا يمر عبر الشبكة)
if (process.argv[2] === 'setadmin-stdin') {
  let input = '';
  process.stdin.setEncoding('utf8');
  process.stdin.on('data', (chunk) => {
    input += chunk;
    if (input.length > 1024) {
      console.error('كلمة المرور أطول من الحد المسموح.');
      process.stdin.destroy();
      process.exitCode = 1;
    }
  });
  process.stdin.on('end', () => {
    const pass = input.replace(/\r?\n$/, '');
    if (adminRec()) {
      console.error('كلمة مرور لوحة الإدارة مضبوطة مسبقاً.');
      process.exitCode = 1;
    } else if (pass.length < 8) {
      console.error('يجب أن تتكون كلمة مرور لوحة الإدارة من 8 أحرف على الأقل.');
      process.exitCode = 1;
    } else {
      writeJson(ADMIN_FILE, hashPassword(pass));
      console.log('تم ضبط كلمة مرور لوحة الإدارة.');
    }
  });
} else if (process.argv[2] === 'setadmin') {
  const pass = String(process.argv[3] || '');
  if (pass.length < 8) { console.log('الاستعمال: node server/server.js setadmin <كلمة_سر_٨_أحرف_على_الأقل>'); process.exit(1); }
  writeJson(ADMIN_FILE, { ...hashPassword(pass), created: Date.now() });
  console.log('تم ضبط كلمة سر لوحة الإدارة.');
  process.exit(0);
} else if (process.argv[2] === 'invite') {
  const name = String(process.argv[3] || '').trim().toLowerCase();
  if (!/^[a-z0-9._-]{2,32}$/.test(name)) {
    console.log('الاستعمال: node server/server.js invite <اسم_المستخدم>');
    process.exit(1);
  }
  const all = users();
  const code = crypto.randomBytes(5).toString('hex').toUpperCase(); // ١٠ أحرف، تُكتب للمنتسب
  const rec = all[name] || { created: Date.now() };
  // كلمة السر القديمة (إن وُجدت) تبقى حتى يُفعَّل الرمز الجديد
  all[name] = { ...rec, invite: { code: hashPassword(code), exp: Date.now() + 48 * 3600 * 1000 } };
  writeJson(USERS_FILE, all);
  console.log(`رمز التفعيل لـ ${name}: ${code}  (صالح ٤٨ ساعة، لمرة واحدة)`);
  process.exit(0);
} else if (process.argv[2] === 'adduser') {
  const name = String(process.argv[3] || '').trim().toLowerCase();
  const pass = String(process.argv[4] || '');
  if (!/^[a-z0-9._-]{2,32}$/.test(name) || pass.length < 6) {
    console.log('الاستعمال: node server/server.js adduser <اسم_بالإنجليزية_أو_أرقام> <كلمة_مرور_٦_أحرف_على_الأقل>');
    process.exit(1);
  }
  const all = users();
  if (all[name]?.firebaseUid) {
    console.error('This account is linked to Firebase; manage it through the admin account screen.');
    process.exit(1);
  }
  all[name] = { ...hashPassword(pass), created: Date.now() };
  writeJson(USERS_FILE, all);
  console.log(`تم إنشاء الحساب: ${name}`);
  process.exit(0);
} else {
  server.listen(PORT, HTTP_HOST, () => {
    console.log(`عقلي الثاني: واجهة HTTP تعمل على ${HTTP_HOST}:${PORT}`);
    if (!HTTPS_ONLY) console.log(`فحص الاتصال: http://<عنوان-الجهاز>:${PORT}/health`);
  });
  if (tlsServer) {
    tlsServer.listen(HTTPS_PORT, HOST, () => console.log(`HTTPS يعمل على https://<عنوان-الجهاز>:${HTTPS_PORT}`));
  }
}
