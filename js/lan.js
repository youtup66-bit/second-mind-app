// الاتصال بخادم المؤسسة الداخلي (وضع «شبكة داخلية» فقط). الخادم يخزن مهام كل حساب بعد تسجيل دخول.
// في وضع الشبكة الداخلية لا نرجع إلى التخزين المحلي عند الخطأ، حتى لا تنقسم المهام بين مكانين.
import { getSetting, setSetting, deleteSetting } from './storage.js';
import { DEFAULT_SERVER } from './net-defaults.js';

const clean = (v) => String(v || '').trim().replace(/\/+$/, '');
let firebaseTokenProvider = async () => '';
export function setFirebaseTokenProvider(provider) {
  firebaseTokenProvider = typeof provider === 'function' ? provider : async () => '';
}

export async function lanOn() {
  return (await getSetting('netMode', 'internet')) === 'lan';
}
async function base() {
  const b = clean(await getSetting('netServer', '')) || DEFAULT_SERVER;
  if (!/^https?:\/\//.test(b)) throw new Error('اكتب عنوان خادم المؤسسة في الإعدادات ← الشبكة.');
  return b;
}
export const lanToken = () => getSetting('lanToken', '');
export const lanMe = () => call('GET', '/api/me');
export const lanBase = () => base();
export async function lanUser() {
  return (await getSetting('lanUser', '')) || '';
}

// الخطأ يحمل code: 'network' عند تعذّر الوصول (لا يمسّ الجلسة)، و'auth' عند رفض الهوية
const lanError = (message, code) => Object.assign(new Error(message), { code });

// خارج شبكة المؤسسة قد لا يرد عنوان الخادم أبداً فينتظر الهاتف دقيقة أو أكثر؛ نكتفي بثوانٍ قليلة
const SEND_TIMEOUT_MS = 4000;
async function send(method, path, body, token) {
  const url = `${await base()}${path}`;
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), SEND_TIMEOUT_MS);
  try {
    return await fetch(url, {
      method,
      headers: { Authorization: `Bearer ${token}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
      cache: 'no-store',
      signal: ctrl.signal,
    });
  } catch {
    throw lanError('تعذّر الوصول إلى خادم المؤسسة. تحقق من الشبكة الداخلية.', 'network');
  } finally { clearTimeout(timer); }
}

// ---- جلسة الخادم الدائمة ----
// الدخول الأول عبر Firebase يحتاج الإنترنت: نبادل رمز Firebase (صالح ساعة) بجلسة خادم مدتها 30 يوماً،
// فيستمر العمل على الشبكة الداخلية دون إنترنت. نجددها في الخلفية كلما توفر الإنترنت وبقي أقل من 25 يوماً.
const RENEW_BEFORE_MS = 25 * 24 * 3600 * 1000;
const RENEW_RETRY_MS = 3600 * 1000; // محاولة تجديد واحدة كل ساعة على الأكثر
const FIREBASE_WAIT_MS = 5000; // دون إنترنت قد يتأخر تحميل Firebase؛ لا ننتظره أكثر من ذلك
let renewing = null;
let lastRenewTry = 0;

async function firebaseTokenQuick() {
  let timer;
  try {
    return await Promise.race([
      firebaseTokenProvider().catch(() => ''),
      new Promise((resolve) => { timer = setTimeout(() => resolve(''), FIREBASE_WAIT_MS); }),
    ]);
  } finally { clearTimeout(timer); }
}
async function storeSession(data) {
  await setSetting('lanToken', data.token);
  await deleteSetting('lanUnlinked');
  await setSetting('lanTokenExp', Number(data.exp) || 0);
  await setSetting('lanTokenUid', data.uid || '');
  if (data.user) await setSetting('lanUser', data.user);
}
async function clearSession() {
  await deleteSetting('lanToken');
  await deleteSetting('lanTokenExp');
  await deleteSetting('lanTokenUid');
}
// يعيد رمز الجلسة الجديدة، أو '' إن لم تتوفر هوية Firebase الآن (لا إنترنت، أو لم يُسجَّل الدخول)
async function exchangeFirebase() {
  const idToken = await firebaseTokenQuick();
  if (!idToken) return '';
  const previous = await getSetting('lanToken', '');
  const res = await send('POST', '/api/session', { previous }, idToken);
  const data = await res.json().catch(() => ({}));
  if (res.ok && data.ok && data.token) { await storeSession(data); return data.token; }
  // الحساب غير مربوط بعد (A110): يعمل التطبيق، ولا مزامنة حتى يُكتب رمز الربط في الإعدادات ← الشبكة
  if (data.error === 'firebase_unlinked') {
    await setSetting('lanUnlinked', true);
    throw Object.assign(lanError('حسابك غير مربوط بخادم المؤسسة بعد. اكتب رمز الربط في الإعدادات ← الشبكة.', 'auth'), { unlinked: true });
  }
  if (data.error === 'account_disabled') { await clearSession(); throw lanError('عُطّل هذا الحساب على خادم المؤسسة. راجع المدير.', 'auth'); }
  return '';
}
let lastExchangeMiss = 0; // آخر مبادلة لم تجد هوية Firebase (لا إنترنت): لا نعيدها قبل دقيقة
function renew() {
  renewing ||= exchangeFirebase()
    .then((token) => { lastExchangeMiss = token ? 0 : Date.now(); return token; },
      // الخادم غير متاح: لا نعيد المحاولة قبل دقيقة، فلا تتأخر كل شاشة بانتظاره
      (err) => { if (err?.code !== 'auth') lastExchangeMiss = Date.now(); throw err; })
    .finally(() => { renewing = null; });
  return renewing;
}
// رمز جلسة صالح للخادم: المحفوظ إن وُجد (دون إنترنت)، وإلا نبادل هوية Firebase بجلسة جديدة
export async function ensureLanSession() {
  const token = await getSetting('lanToken', '');
  if (!token) return Date.now() - lastExchangeMiss < 60000 ? '' : renew();
  const exp = Number(await getSetting('lanTokenExp', 0)) || 0;
  const now = Date.now();
  if (await getSetting('lanTokenUid', '') && exp && exp - now < RENEW_BEFORE_MS && now - lastRenewTry > RENEW_RETRY_MS) {
    lastRenewTry = now;
    renew().catch(() => {}); // في الخلفية: الجلسة الحالية ما زالت صالحة
  }
  return token;
}

async function call(method, path, body) {
  let token = await ensureLanSession();
  if (!token) throw lanError('سجّل الدخول مرة واحدة وأنت متصل بالإنترنت، ثم يعمل التطبيق على شبكة المؤسسة دونه.', 'auth');
  let res = await send(method, path, body, token);
  let data = await res.json().catch(() => ({}));
  // الجلسة انتهت أو أُلغيت: نطلب جلسة جديدة من Firebase مرة واحدة (تنجح إن توفر الإنترنت)
  if (res.status === 401) {
    await clearSession();
    const fresh = await renew();
    if (fresh) {
      token = fresh;
      res = await send(method, path, body, token);
      data = await res.json().catch(() => ({}));
    }
  }
  if (res.status === 401) {
    await clearSession();
    throw lanError('انتهت جلسة خادم المؤسسة. اتصل بالإنترنت وافتح التطبيق، أو سجّل الدخول من الإعدادات ← الشبكة.', 'auth');
  }
  if (!res.ok || !data.ok) {
    const messages = {
      locked: 'توقفت المحاولات مؤقتاً. انتظر خمس دقائق ثم حاول مجدداً.',
      account_disabled: 'عُطّل هذا الحساب على خادم المؤسسة. راجع المدير.',
    };
    // الرفض بسبب الصلاحيات (403) يحمل سببه بالعربية من الخادم
    throw new Error(messages[data.error] || (res.status === 403 && data.error) || 'تعذّر الاتصال بخادم المؤسسة أو أن الحساب غير مرتبط.');
  }
  return data;
}

export async function lanLogin(username, password) {
  const user = String(username || '').trim().toLowerCase();
  const res = await fetch(`${await base()}/api/login`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ username: user, password: String(password || '') }),
    cache: 'no-store',
  }).catch(() => null);
  if (!res) throw new Error('تعذّر الوصول إلى خادم المؤسسة. تحقق من الشبكة الداخلية.');
  const data = await res.json().catch(() => ({}));
  if (res.status === 429) throw new Error('الحساب مقفل مؤقتاً بسبب محاولات فاشلة. انتظر ٥ دقائق.');
  if (!res.ok || !data.ok) throw new Error('اسم المستخدم أو كلمة المرور غير صحيحة.');
  await storeSession({ token: data.token, exp: data.exp, uid: '', user: data.user });
  return data.user;
}
// اسم المستخدم اختياري: الخادم يأخذه من هوية Firebase نفسها (المنتسب سجّل به في التطبيق)
export async function lanLinkFirebase(username, code) {
  const token = await firebaseTokenProvider().catch(() => '');
  if (!token) throw new Error('سجّل الدخول عبر Firebase أولاً، ثم أعد ربط الحساب بالخادم.');
  const res = await fetch(`${await base()}/api/link`, {
    method: 'POST',
    headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
    body: JSON.stringify({ username: String(username || '').trim().toLowerCase(), code: String(code || '').trim().toUpperCase() }),
    cache: 'no-store',
  }).catch(() => null);
  if (!res) throw new Error('تعذّر الوصول إلى خادم المؤسسة. تحقق من الشبكة الداخلية.');
  const data = await res.json().catch(() => ({}));
  if (res.status === 429 || data.error === 'locked') throw new Error('توقفت المحاولات مؤقتاً. انتظر خمس دقائق ثم حاول مجدداً.');
  if (!res.ok || !data.ok) {
    const messages = {
      link_invalid: `رمز الربط غير صحيح. بقي ${Number(data.left) || 0} ${Number(data.left) > 2 && Number(data.left) < 11 ? 'محاولات' : 'محاولة'} قبل أن يُقفل الحساب.`,
      link_locked: 'أُقفل الحساب بعد 10 محاولات خاطئة. اطلب من المسؤول إنشاء حساب جديد.',
      link_unknown: 'اسم المستخدم غير موجود على خادم المؤسسة. تأكد أنك سجّلت بالاسم الذي أرسله إليك المسؤول.',
      link_wrong_user: 'رمز الربط لحساب آخر غير الحساب الذي سجّلت به.',
      account_disabled: 'هذا الحساب موقوف على خادم المؤسسة. راجع المسؤول.',
      link_conflict: 'حساب الخادم مرتبط بهوية Firebase أخرى. راجع مدير الخادم.',
      uid_already_linked: 'هوية Firebase هذه مرتبطة بحساب خادم آخر.',
      unauthorized: 'انتهت جلسة Firebase أو تعذّر التحقق منها. سجّل الدخول مجدداً.',
    };
    throw new Error(messages[data.error] || 'تعذّر ربط الحساب بخادم المؤسسة.');
  }
  // الخادم يعطي جلسة دائمة مع الربط؛ الخادم الأقدم لا يعطيها فنبادلها عند أول طلب
  if (data.token) await storeSession(data);
  else await setSetting('lanUser', data.user);
  return data.user;
}
export async function lanLogout() {
  const token = await getSetting('lanToken', '');
  if (token) {
    const b = clean(await getSetting('netServer', ''));
    if (/^https?:\/\//.test(b)) fetch(`${b}/api/logout`, { method: 'POST', headers: { Authorization: `Bearer ${token}` } }).catch(() => {});
  }
  await clearSession();
  await deleteSetting('lanUser');
  lastExchangeMiss = 0; // دخول جديد بعدها يبادل فوراً
}

export async function lanListTasks() {
  return (await call('GET', '/api/tasks')).tasks || [];
}
export async function lanSaveTasks(tasks) {
  await call('PUT', '/api/tasks', { tasks });
}

// ربط حساب الخادم بهوية Firebase برمز لمرة واحدة يصدره المدير
// تفعيل الحساب وإيقافه من الكرات (A111، للمدير): who = { uid } أو { username }
export async function lanSetDisabled(who, disabled) { return call('POST', '/api/accounts/disable', { ...who, disabled: !!disabled }); }
export async function lanMembers() { return (await call('GET', '/api/members')).members || []; }
// ما يراه المطوّر (A113): يقرؤه المدير والمطوّر، ويكتبه المدير فقط
export const lanDevPerms = () => call('GET', '/api/dev-perms');
export const lanSetDevPerms = (mode, items) => call('PUT', '/api/dev-perms', { mode, items });
export const lanPoints = () => call('GET', '/api/points');
export const lanStructure = async () => (await call('GET', '/api/structure')).structure || null;
export async function lanActivate(username, code) {
  return lanLinkFirebase(username, code);
}
