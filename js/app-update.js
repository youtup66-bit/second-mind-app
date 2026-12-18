// تحديث الصفحة من داخل تطبيق الأندرويد (زر في الإعدادات): ينزّل الملفات المتغيّرة من النسخة التجريبية
// ويعيد تحميل التطبيق. يعمل فقط داخل الـ APK؛ في المتصفح لا يظهر الزر.
import { IS_BUNDLED } from './env.js';
import { lanOn, lanBase } from './lan.js';

const handlers = new Set();
if (typeof window !== 'undefined') {
  // التطبيق يرسل تقدم التحديث إلى هذه الدالة
  // أحداث التحديث الضمني (silent) لا تصل إلى شاشة التحديث اليدوي
  window.__aqliApp = (ev) => { if (!ev?.silent) handlers.forEach((h) => h(ev)); };
}

export const canUpdateApp = () => IS_BUNDLED && !!window.AqliApp;

// الإصدار الحالي المثبّت في التطبيق
export const appVersion = () => {
  try { return window.AqliApp.version(); } catch { return ''; }
};

// يبدأ التحديث. onEvent(ev) يستقبل: start و progress و done و uptodate و error
// التحديث عبر الإنترنت دائماً (خادم المؤسسة للمزامنة فقط)؛ إن تعذّر الإنترنت وكان الخادم مضبوطاً نجرّبه بديلاً.
export function startAppUpdate(onEvent) {
  let triedServer = false;
  const relay = async (ev) => {
    if (ev?.type === 'error' && !triedServer && typeof window.AqliApp.updateFromServer === 'function' && await lanOn().catch(() => false)) {
      triedServer = true;
      try { window.AqliApp.updateFromServer(await lanBase()); return; } catch { /* نعرض خطأ الإنترنت */ }
    }
    onEvent(ev);
  };
  handlers.add(relay);
  const off = () => handlers.delete(relay);
  Promise.resolve().then(() => {
    window.AqliApp.update();
  }).catch((err) => {
    onEvent({ type: 'error', message: String(err.message || err) });
    off();
  });
  return off;
}

// ---- التحديث الضمني (A108) ----
// يفحص بصمت عند فتح التطبيق، وعند العودة إليه بعد ساعة على الأقل من آخر فحص: إن وُجد إصدار أحدث
// ينزّله التطبيق في الخلفية، ويطبّقه عند الفتح التالي (لا يقاطع المستخدم وهو يكتب أو يتحدث).
const CHECK_EVERY = 60 * 60 * 1000;
let lastCheck = 0;
const canSilent = () => canUpdateApp() && typeof window.AqliApp.updateSilently === 'function';

function silentCheck() {
  if (!canSilent() || !navigator.onLine || Date.now() - lastCheck < CHECK_EVERY) return;
  lastCheck = Date.now();
  try { window.AqliApp.updateSilently(); } catch { /* يُعاد الفحص لاحقاً */ }
}

// يعيد رقم الإصدار إن طُبّق تحديث عند هذا الفتح (مرة واحدة)
export function justUpdated() {
  try { return canSilent() ? String(window.AqliApp.justUpdated() || '') : ''; } catch { return ''; }
}

export function startSilentUpdates() {
  if (!canSilent()) return;
  setTimeout(silentCheck, 8000); // بعد أن يستقر التطبيق
  document.addEventListener('visibilitychange', () => { if (!document.hidden) silentCheck(); });
}
