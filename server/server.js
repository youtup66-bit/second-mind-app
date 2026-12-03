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

const PORT = Number(process.env.PORT) || 8080;
const HOST = process.env.HOST || '0.0.0.0'; // يستقبل من الشبكة المحلية
const ROOT = path.resolve(__dirname, '..'); // جذر المشروع (فيه index.html)
// مجلد البيانات: خارج مجلد الكود حتى لا يمسّه التحديث، ويُحدَّد بمتغير AQLI_DATA (الافتراضي server/data)
const DATA = process.env.AQLI_DATA ? path.resolve(process.env.AQLI_DATA) : path.join(__dirname, 'data');
const USERS_FILE = path.join(DATA, 'users.json');
const TASKS_FILE = path.join(DATA, 'tasks.json');
const STRUCTURE_FILE = path.join(DATA, 'structure.json');
const APPLIED_FILE = path.join(DATA, 'applied.json'); // معرّفات العمليات المطبّقة (لمنع التكرار)
const MAX_APPLIED = 5000;
const UPDATE_FILE = path.join(DATA, 'update.json'); // نقطة الرجوع: الالتزام السابق والفرع
const UPDATE_BRANCHES = ['main', 'dev']; // الفروع المسموح بالتحديث منها فقط
const MAX_STRUCTURE = 2 * 1024 * 1024; // 2MB
const ADMIN_FILE = path.join(DATA, 'admin.json');
const ADMIN_HTML = path.join(__dirname, 'admin.html');
const STARTED = Date.now();
const LOCAL = new Set(['127.0.0.1', '::1', '::ffff:127.0.0.1']);
const adminSessions = new Map(); // token -> exp
const VERSION = fs.readFileSync(path.join(ROOT, 'sw.js'), 'utf8').match(/const VERSION = (\d+)/)?.[1] || '0';
const MAX_BODY = 1024 * 1024; // 1MB
const MAX_TASKS = 500;
const ROLES = ['manager', 'head', 'assistant', 'member']; // مدير، مسؤول، معاون، موظف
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
function writeJson(file, data) {
  fs.mkdirSync(DATA, { recursive: true });
  const tmp = `${file}.tmp`;
  fs.writeFileSync(tmp, JSON.stringify(data));
  fs.renameSync(tmp, file); // كتابة ذرية: لا يتلف الملف إن انقطعت الكهرباء أثناء الكتابة
}
const users = () => readJson(USERS_FILE, {});
const allTasks = () => readJson(TASKS_FILE, {});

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
const sessions = new Map(); // token -> { user, exp }
const failures = new Map(); // اسم المستخدم -> { n, until }

function newSession(user) {
  const token = crypto.randomBytes(32).toString('hex');
  sessions.set(token, { user, exp: Date.now() + SESSION_MS });
  return token;
}
function userFromAuth(req) {
  const m = /^Bearer ([0-9a-f]{64})$/.exec(req.headers.authorization || '');
  if (!m) return null;
  const s = sessions.get(m[1]);
  if (!s || s.exp < Date.now()) { sessions.delete(m[1]); return null; }
  return s.user;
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
// يتحقق من توقيع رمز Firebase ومشروعه، ويُعيد معرّف المستخدم (uid)
async function verifyFirebaseToken(token) {
  const parts = String(token || '').split('.');
  if (parts.length !== 3) throw new Error('bad token');
  const [h, p, sig] = parts;
  const header = JSON.parse(b64url(h).toString('utf8'));
  const payload = JSON.parse(b64url(p).toString('utf8'));
  const project = process.env.AQLI_PROJECT_ID;
  if (!project) throw new Error('AQLI_PROJECT_ID غير مضبوط على الخادم');
  if (header.alg !== 'RS256') throw new Error('alg');
  const pem = (await fbCerts())[header.kid];
  if (!pem) throw new Error('kid');
  const ok = crypto.createVerify('RSA-SHA256').update(`${h}.${p}`).verify(pem, b64url(sig));
  if (!ok) throw new Error('signature');
  const now = Math.floor(Date.now() / 1000);
  if (payload.aud !== project || payload.iss !== `https://securetoken.google.com/${project}`) throw new Error('project');
  if (!(payload.exp > now) || payload.iat > now + 300 || !payload.sub) throw new Error('claims');
  return payload.sub;
}
const backupFile = (uid) => path.join(DATA, 'backups', `${uid.replace(/[^A-Za-z0-9_-]/g, '')}.json`);

// ---------- واجهة /api ----------
async function handleApi(req, res, pathname) {
  // نسخ بيانات الجهاز: يُرسل الجهاز رمز Firebase، والخادم يتحقق منه ثم يحفظ النسخة باسم صاحبها
  if (pathname === '/api/backup' && req.method === 'POST') {
    const m = /^Bearer (.+)$/.exec(req.headers.authorization || '');
    let uid;
    try { uid = await verifyFirebaseToken(m ? m[1] : ''); } catch (e) { return sendJson(res, 401, { ok: false, error: 'unauthorized: ' + e.message }); }
    const body = await readBody(req, MAX_BACKUP);
    fs.mkdirSync(path.join(DATA, 'backups'), { recursive: true });
    const file = backupFile(uid);
    fs.writeFileSync(`${file}.tmp`, JSON.stringify({ at: Date.now(), data: body }));
    fs.renameSync(`${file}.tmp`, file);
    return sendJson(res, 200, { ok: true, at: Date.now() });
  }
  if (pathname === '/api/backup/info' && req.method === 'GET') {
    const m = /^Bearer (.+)$/.exec(req.headers.authorization || '');
    let uid;
    try { uid = await verifyFirebaseToken(m ? m[1] : ''); } catch { return sendJson(res, 401, { ok: false, error: 'unauthorized' }); }
    try { const j = JSON.parse(fs.readFileSync(backupFile(uid), 'utf8')); return sendJson(res, 200, { ok: true, at: j.at }); }
    catch { return sendJson(res, 200, { ok: true, at: 0 }); }
  }

  // تسجيل الدخول: كلمة المرور تُرسل لأول مرة عبر الشبكة المحلية (HTTP). الحل الكامل HTTPS في الخطوة التالية.
  if (pathname === '/api/login' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    const pass = String(body.password || '');
    const f = failures.get(name);
    if (f && f.until > Date.now()) return sendJson(res, 429, { ok: false, error: 'locked' });
    const rec = users()[name];
    if (!rec || rec.disabled || !pass || !checkPassword(pass, rec)) {
      const expired = f && f.until > 0 && f.until <= Date.now(); // انتهى القفل: نبدأ العدّ من جديد
      const n = (f && !expired ? f.n : 0) + 1;
      failures.set(name, { n, until: n >= 8 ? Date.now() + LOCK_MS : 0 });
      return sendJson(res, 401, { ok: false, error: 'bad credentials' });
    }
    failures.delete(name);
    return sendJson(res, 200, { ok: true, token: newSession(name), user: name });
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
    if (m) sessions.delete(m[1]);
    return sendJson(res, 200, { ok: true });
  }

  const user = userFromAuth(req);
  if (!user) return sendJson(res, 401, { ok: false, error: 'unauthorized' });

  // الهيكل (الكرات والأعضاء وأماكنهم): يقرأه كل حساب مسجّل، ويكتبه المدير فقط
  if (pathname === '/api/structure' && req.method === 'GET') {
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
    const body = await readBody(req, MAX_STRUCTURE);
    const ops = Array.isArray(body.ops) ? body.ops.slice(0, 200) : [];
    const applied = readJson(APPLIED_FILE, []);
    const seen = new Set(applied);
    const acked = [];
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
        fs.writeFileSync(`${STRUCTURE_FILE}.tmp`, JSON.stringify({ ...st, savedAt: Number(op.at) || Date.now(), savedBy: user }));
        fs.renameSync(`${STRUCTURE_FILE}.tmp`, STRUCTURE_FILE);
      } else {
        continue; // أنواع أخرى تُضاف في المراحل التالية
      }
      seen.add(op.id); applied.push(op.id); acked.push(op.id);
    }
    writeJson(APPLIED_FILE, applied.slice(-MAX_APPLIED));
    return sendJson(res, 200, { ok: true, acked });
  }

  // الأعضاء: من لهم حسابات على الخادم وأدوارهم ومكانهم
  if (pathname === '/api/members' && req.method === 'GET') {
    const all = users();
    return sendJson(res, 200, { ok: true, members: Object.entries(all)
      .filter(([, r]) => r.hash && !r.disabled)
      .map(([u, r]) => ({ username: u, name: r.name || u, role: r.role || 'member', node: r.node || '' })) });
  }

  if (pathname === '/api/me' && req.method === 'GET') {
    const rec = users()[user] || {};
    return sendJson(res, 200, { ok: true, user, name: rec.name || user, role: rec.role || 'member', node: rec.node || '', title: rec.title || '' });
  }

  if (pathname === '/api/tasks' && req.method === 'GET') {
    return sendJson(res, 200, { ok: true, tasks: allTasks()[user] || [] });
  }
  if (pathname === '/api/tasks' && req.method === 'PUT') {
    const body = await readBody(req);
    if (!Array.isArray(body.tasks)) return sendJson(res, 400, { ok: false, error: 'tasks must be an array' });
    const all = allTasks();
    all[user] = body.tasks.slice(0, MAX_TASKS);
    writeJson(TASKS_FILE, all);
    return sendJson(res, 200, { ok: true, count: all[user].length });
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
      branch: branch || 'غير معروف',
      commit: commit || '',
      port: PORT,
      ips,
      uptimeMin: Math.floor((Date.now() - STARTED) / 60000),
      users: Object.keys(users()).length,
      tasks: Object.values(all).reduce((n, list) => n + (Array.isArray(list) ? list.length : 0), 0),
      dataDir: DATA,
    });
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
      active: !!r.hash && !r.disabled,
      disabled: !!r.disabled,
      pendingInvite: !!(r.invite && r.invite.exp > Date.now()),
      inviteExp: r.invite ? r.invite.exp : 0,
    })) });
  }
  if (pathname === '/admin/api/users' && req.method === 'POST') {
    const body = await readBody(req);
    const name = String(body.username || '').trim().toLowerCase();
    if (!/^[a-z0-9._-]{2,32}$/.test(name)) return sendJson(res, 400, { ok: false, error: 'اسم المستخدم بالإنجليزية والأرقام (٢ إلى ٣٢ حرفاً)' });
    const all = users();
    if (all[name] && all[name].hash) return sendJson(res, 409, { ok: false, error: 'هذا الحساب موجود ومفعّل' });
    const code = crypto.randomBytes(5).toString('hex').toUpperCase(); // ١٠ أحرف، تُعرض مرة واحدة
    const role = ROLES.includes(body.role) ? body.role : 'member';
    const displayName = String(body.name || name).trim().slice(0, 60);
    const node = String(body.node || '').trim().slice(0, 80);
    all[name] = { ...(all[name] || { created: Date.now() }), name: displayName, role, node, invite: { code: hashPassword(code), exp: Date.now() + 48 * 3600 * 1000 } };
    writeJson(USERS_FILE, all);
    return sendJson(res, 200, { ok: true, username: name, code, hours: 48 });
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

  // ---- لوحة الإدارة: من الكمبيوتر نفسه فقط ----
  if (url.pathname === '/admin' || url.pathname.startsWith('/admin/')) {
    if (!LOCAL.has(req.socket.remoteAddress)) { res.writeHead(403); res.end('forbidden'); return; }
    try { return await handleAdmin(req, res, url.pathname); }
    catch (err) { return sendJson(res, err.status || 500, { ok: false, error: err.status ? err.message : 'server error' }); }
  }

  if (url.pathname.startsWith('/api/')) {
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
  const file = path.normalize(path.join(ROOT, rel));
  if (!file.startsWith(ROOT + path.sep) && file !== ROOT) { res.writeHead(403); res.end('forbidden'); return; }
  // لا نعرض ملفات الخادم أو بياناته أو الإعدادات الحساسة
  if (rel.startsWith('/.') || rel.startsWith('/server/') || rel.startsWith('/firebase/') || rel.startsWith('/.github')) { res.writeHead(404); res.end('not found'); return; }

  fs.readFile(file, (err, data) => {
    if (err) { res.writeHead(404); res.end('not found'); return; }
    res.writeHead(200, { 'Content-Type': TYPES[path.extname(file)] || 'application/octet-stream', 'Cache-Control': 'no-cache' });
    res.end(req.method === 'HEAD' ? undefined : data);
  });
};
const server = http.createServer(handler);
// HTTPS اختياري: يُفعَّل بمتغير AQLI_PFX (ملف الشهادة) وAQLI_PFX_PASS (كلمة سره)
const TLS_PFX = process.env.AQLI_PFX;
const tlsServer = TLS_PFX ? https.createServer({ pfx: fs.readFileSync(TLS_PFX), passphrase: process.env.AQLI_PFX_PASS || '' }, handler) : null;

// أمر إنشاء الحساب من الطرفية (لا يمر عبر الشبكة)
if (process.argv[2] === 'setadmin') {
  const pass = String(process.argv[3] || '');
  if (pass.length < 8) { console.log('الاستعمال: node server/server.js setadmin <كلمة_سر_٨_أحرف_على_الأقل>'); process.exit(1); }
  writeJson(ADMIN_FILE, { ...hashPassword(pass), created: Date.now() });
  console.log('تم ضبط كلمة سر لوحة الإدارة.');
  process.exit(0);
}

if (process.argv[2] === 'invite') {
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
}

if (process.argv[2] === 'adduser') {
  const name = String(process.argv[3] || '').trim().toLowerCase();
  const pass = String(process.argv[4] || '');
  if (!/^[a-z0-9._-]{2,32}$/.test(name) || pass.length < 6) {
    console.log('الاستعمال: node server/server.js adduser <اسم_بالإنجليزية_أو_أرقام> <كلمة_مرور_٦_أحرف_على_الأقل>');
    process.exit(1);
  }
  const all = users();
  all[name] = { ...hashPassword(pass), created: Date.now() };
  writeJson(USERS_FILE, all);
  console.log(`تم إنشاء الحساب: ${name}`);
  process.exit(0);
} else {
  server.listen(PORT, HOST, () => {
    console.log(`عقلي الثاني: الخادم يعمل على http://${HOST === '0.0.0.0' ? '<عنوان-الجهاز>' : HOST}:${PORT}`);
    console.log(`فحص الاتصال: http://<عنوان-الجهاز>:${PORT}/health`);
  });
  if (tlsServer) {
    const HTTPS_PORT = Number(process.env.AQLI_HTTPS_PORT) || 8443;
    tlsServer.listen(HTTPS_PORT, HOST, () => console.log(`HTTPS يعمل على https://<عنوان-الجهاز>:${HTTPS_PORT}`));
  }
}
