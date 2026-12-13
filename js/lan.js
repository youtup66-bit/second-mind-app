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

async function send(method, path, body, token) {
  const url = `${await base()}${path}`;
  try {
    return await fetch(url, {
      method,
      headers: { Authorization: `Bearer ${token}`, ...(body ? { 'Content-Type': 'application/json' } : {}) },
      body: body ? JSON.stringify(body) : undefined,
      cache: 'no-store',
    });
  } catch {
    throw lanError('تعذّر الوصول إلى خادم المؤسسة. تحقق من الشبكة الداخلية.', 'network');
  }
}

async function call(method, path, body) {
  const firebaseToken = await firebaseTokenProvider().catch(() => '');
  const legacyToken = await getSetting('lanToken', '');
  let token = firebaseToken || legacyToken;
  if (!token) throw lanError('سجّل الدخول إلى خادم المؤسسة من الإعدادات ← الشبكة أولاً.', 'auth');
  let res = await send(method, path, body, token);
  let data = await res.json().catch(() => ({}));
  // حساب قديم لم يُربط بعد وصاحبه مسجّل في Firebase: نكمل بجلسة الخادم القديمة
  if (res.status === 401 && data.error === 'firebase_unlinked' && legacyToken && token !== legacyToken) {
    token = legacyToken;
    res = await send(method, path, body, token);
    data = await res.json().catch(() => ({}));
  }
  if (res.status === 401) {
    if (data.error === 'firebase_unlinked') throw lanError('سجّل الدخول عبر Firebase ثم اربط الحساب برمز يصدره مدير الخادم.', 'auth');
    if (token === firebaseToken) throw lanError('تعذّر التحقق من جلسة Firebase. سجّل الدخول مجدداً.', 'auth');
    await deleteSetting('lanToken');
    throw lanError('انتهت جلسة خادم المؤسسة. سجّل الدخول من الإعدادات ← الشبكة.', 'auth');
  }
  if (!res.ok || !data.ok) {
    const messages = {
      locked: 'توقفت المحاولات مؤقتاً. انتظر خمس دقائق ثم حاول مجدداً.',
      account_disabled: 'عُطّل هذا الحساب على خادم المؤسسة. راجع المدير.',
    };
    throw new Error(messages[data.error] || 'تعذّر الاتصال بخادم المؤسسة أو أن الحساب غير مرتبط.');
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
  await setSetting('lanToken', data.token);
  await setSetting('lanUser', data.user);
  return data.user;
}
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
      link_invalid: 'اسم المستخدم أو رمز الربط غير صحيح، أو انتهت صلاحيته.',
      link_conflict: 'حساب الخادم مرتبط بهوية Firebase أخرى. راجع مدير الخادم.',
      uid_already_linked: 'هوية Firebase هذه مرتبطة بحساب خادم آخر.',
      unauthorized: 'انتهت جلسة Firebase أو تعذّر التحقق منها. سجّل الدخول مجدداً.',
    };
    throw new Error(messages[data.error] || 'تعذّر ربط الحساب بخادم المؤسسة.');
  }
  await setSetting('lanUser', data.user);
  return data.user;
}
export async function lanLogout() {
  const token = await getSetting('lanToken', '');
  if (token) {
    const b = clean(await getSetting('netServer', ''));
    if (/^https?:\/\//.test(b)) fetch(`${b}/api/logout`, { method: 'POST', headers: { Authorization: `Bearer ${token}` } }).catch(() => {});
  }
  await deleteSetting('lanToken');
  await deleteSetting('lanUser');
}

export async function lanListTasks() {
  return (await call('GET', '/api/tasks')).tasks || [];
}
export async function lanSaveTasks(tasks) {
  await call('PUT', '/api/tasks', { tasks });
}

// ربط حساب الخادم بهوية Firebase برمز لمرة واحدة يصدره المدير
export async function lanActivate(username, code) {
  return lanLinkFirebase(username, code);
}
