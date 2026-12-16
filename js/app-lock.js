// الدخول بالبصمة (داخل تطبيق Android فقط): قفل محلي للتطبيق على الهاتف.
// الهوية تثبت مرة واحدة بالإنترنت (Firebase)، وتبقى الجلسة والبيانات محفوظة على الجهاز؛
// بعدها يكون الدخول العادي بالبصمة (أو رمز قفل الهاتف) دون حاجة إلى الإنترنت.
// يُطلب عند فتح التطبيق، وعند العودة إليه بعد أكثر من خمس دقائق في الخلفية.
import { getSetting } from './storage.js';
import { IS_BUNDLED } from './env.js';

const RELOCK_MS = 5 * 60 * 1000;
let locked = false;
let hiddenAt = 0;
let seq = 0;
const waiting = new Map();

if (typeof window !== 'undefined') {
  // التطبيق الأصلي يرسل نتيجة البصمة إلى هذه الدالة
  window.__aqliBio = (id, ok, message) => {
    const done = waiting.get(id);
    if (!done) return;
    waiting.delete(id);
    done({ ok: Boolean(ok), message: String(message || '') });
  };
}

export function bioAvailable() {
  try { return IS_BUNDLED && typeof window.AqliApp?.biometricAvailable === 'function' && window.AqliApp.biometricAvailable(); }
  catch { return false; }
}

// حساب مسجّل على هذا الجهاز: جلسة خادم محفوظة، أو دور مؤسسة محفوظ من آخر دخول
async function signedIn() {
  return Boolean(await getSetting('lanToken', '')) || Boolean(await getSetting('orgRole', null));
}

function askFingerprint() {
  return new Promise((resolve) => {
    const id = `bio${++seq}`;
    waiting.set(id, resolve);
    try { window.AqliApp.biometricUnlock(id); }
    catch (err) { waiting.delete(id); resolve({ ok: false, message: String(err?.message || err) }); }
  });
}

export async function lockIfNeeded() {
  if (locked || !bioAvailable()) return;
  if ((await getSetting('bioLock', true)) === false || !(await signedIn())) return;
  locked = true;
  const el = document.createElement('div');
  el.className = 'app-lock';
  el.setAttribute('role', 'dialog');
  el.setAttribute('aria-label', 'الدخول بالبصمة');
  el.innerHTML = `
    <div class="auth-hero" aria-hidden="true">
      <div class="auth-glow"></div>
      <div class="auth-orb"><svg width="46" height="46" viewBox="0 0 24 24" fill="none" stroke="#f0fff7" stroke-width="1.6"><path d="M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9z"/><path d="M19 17l.7 1.8L21.5 19.5l-1.8.7L19 22l-.7-1.8-1.8-.7 1.8-.7z"/></svg></div>
      <h2 class="auth-title">قسم الاتصالات</h2>
      <p class="auth-sub">الدخول بالبصمة، دون حاجة إلى الإنترنت</p>
    </div>
    <button type="button" class="btn app-lock__go">👆 الدخول بالبصمة</button>
    <p class="status app-lock__msg" role="status"></p>`;
  document.body.append(el);
  const btn = el.querySelector('.app-lock__go');
  const msg = el.querySelector('.app-lock__msg');
  const attempt = async () => {
    btn.disabled = true;
    msg.textContent = '';
    const { ok, message } = await askFingerprint();
    btn.disabled = false;
    if (ok) { el.remove(); locked = false; return; }
    msg.textContent = message || 'لم يتم التحقق. اضغط الزر للمحاولة مجدداً.';
    msg.className = 'status status--err app-lock__msg';
  };
  btn.addEventListener('click', attempt);
  attempt();
}

if (typeof document !== 'undefined') {
  document.addEventListener('visibilitychange', () => {
    if (document.visibilityState === 'hidden') hiddenAt = Date.now();
    else if (hiddenAt && Date.now() - hiddenAt > RELOCK_MS) lockIfNeeded();
  });
}
