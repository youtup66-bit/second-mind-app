// الموجّه البسيط بين الشاشات
import * as home from './screens/home.js';
import * as mind from './screens/mind.js';
import * as folder from './screens/folder.js';
import * as settings from './screens/settings.js';
import * as org from './screens/org.js';
import * as staff from './screens/staff.js';
import * as group from './screens/group.js';
import * as chats from './screens/chats.js';
import * as branch from './screens/branch.js';
import * as tasks from './screens/tasks.js';
import * as structure from './screens/structure.js';
import * as points from './screens/points.js';
import * as reports from './screens/reports.js';
import * as dev from './screens/dev.js';
import { checkReminders } from './org-insights.js';
import { scanSoon } from './points.js';
import { enrichSoon } from './org-mind.js';
import { setOrbVisible } from './orb-float.js';
import { startGroupSync, groupEvents, unreadCount, groupBranch, waitBranch } from './group.js';
import { autoSnapshot } from './backup.js';
import { getSetting } from './storage.js';
import { applyPalette } from './appearance.js';
import { IS_DEV, IS_BUNDLED } from './env.js';
import { loadCategories } from './categories.js';

const routes = { home, mind, folder, settings, org, join: org, staff, group, chats, branch, tasks, structure, points, reports, dev };
const app = document.getElementById('app');
const titleEl = document.getElementById('screen-title');

let current = null;
let navId = 0;

// الموظف: منشورات الأعمال والإعدادات فقط (لا عقل ولا مساعد ولا ذكاء)
const EMPLOYEE_ROUTES = new Set(['group', 'chats', 'branch', 'tasks', 'settings', 'org', 'join']);
// المطوّر (A113): نظرة للقراءة فقط بما يسمح به المدير؛ «المحادثات» عنده هي شاشة النظرة (زر الرجوع في الهاتف يعتبرها الرئيسية)
const DEVELOPER_ROUTES = new Set(['chats', 'dev', 'settings', 'org', 'join']);
// ما يفتحه المسؤول بحسب خيارات إظهاره (يقررها رئيس القسم)
const officialAllows = (name) => {
  const p = groupBranch()?.perms || {};
  return (name === 'mind' && p.mind) || (name === 'home' && p.assistant);
};
let role = null;

// شاشة الافتتاح تبقى لحظة قصيرة (٩٠٠ ms على الأقل) ثم تتلاشى عند أول شاشة
const SPLASH_MIN_MS = 900;
const splashStart = Date.now();
let splashGone = false;
function hideSplash() {
  if (splashGone) return;
  splashGone = true;
  const el = document.getElementById('boot-splash');
  if (!el) return;
  const wait = Math.max(0, SPLASH_MIN_MS - (Date.now() - splashStart));
  setTimeout(() => {
    el.classList.add('is-gone');
    setTimeout(() => el.remove(), 400);
  }, wait);
}
// احتياط: إن تأخر أول عرض لأي سبب، تختفي الشاشة بعد ٤ ثوانٍ لا تبقى إلى الأبد
setTimeout(hideSplash, 4000);

let lastRoute = '';
async function navigate() {
  const myNav = ++navId;
  await roleReady;
  if (myNav !== navId) return;
  const hasExplicitRoute = Boolean(location.hash);
  // رئيس القسم يبدأ من المحادثات (المساعد كرة فيها)، والموظف من الأعمال
  let name = location.hash.replace(/^#\//, '').split('?')[0] || (role === 'employee' || role === 'manager' || role === 'developer' ? 'chats' : 'org');
  // جلسة Firebase المحفوظة: يفتح التطبيق على الكرة الرئيسية دون إجبار المستخدم على شاشة ربط الخادم.
  if (!hasExplicitRoute && name === 'org' && await getSetting('firebaseBootstrap', false)) name = 'chats';
  // «الأعمال» صارت جزءاً من المحادثات: الروابط القديمة تُحوَّل إليها مع المجموعة المفتوحة
  if (name === 'group') {
    const q = location.hash.split('?')[1];
    history.replaceState(null, '', `#/chats${q ? `?${q}` : ''}`);
    name = 'chats';
  }
  // المسؤول عند فتح التطبيق: ننتظر فرعه لحظة قبل الحكم على المساعد والعقل
  if (role === 'employee' && (name === 'home' || name === 'mind') && !groupBranch()) {
    await waitBranch();
    if (myNav !== navId) return;
  }
  if (role === 'employee' && !EMPLOYEE_ROUTES.has(name) && !officialAllows(name)) {
    name = 'chats';
    history.replaceState(null, '', '#/chats');
  }
  if (role === 'developer') {
    if (!DEVELOPER_ROUTES.has(name)) history.replaceState(null, '', '#/chats');
    if (!DEVELOPER_ROUTES.has(name) || name === 'chats') name = 'dev';
  }
  // الإعدادات لا تُفتح قبل التسجيل بالمؤسسة: تُفتح شاشة الدخول بدلاً منها
  if (name === 'settings' && !role && !(await getSetting('firebaseBootstrap', false))) {
    name = 'org';
    history.replaceState(null, '', '#/org');
  }
  const screen = routes[name] || home;
  // الشاشة السابقة داخل التطبيق (لزر الرجوع في الإعدادات)
  if (lastRoute && lastRoute !== name) sessionStorage.setItem('prevRoute', lastRoute);
  else if (!lastRoute) sessionStorage.removeItem('prevRoute');
  lastRoute = name;

  current?.unmount?.();
  // كل شاشة تحصل على حاوية خاصة، فلا تتداخل شاشة بطيئة مع التالية
  const view = document.createElement('div');
  view.className = 'view';
  app.replaceChildren(view);
  hideSplash();
  titleEl.textContent = screen.title;
  document.body.classList.toggle('on-home', screen === home);
  document.body.classList.toggle('on-group', screen === group || screen === chats || screen === tasks);
  document.body.classList.toggle('on-structure', screen === structure || screen === branch);
  document.body.classList.toggle('on-mind', screen === mind);
  document.body.classList.toggle('on-staffnav', screen === staff || screen === points || screen === reports);
  document.title = `${screen.title} · عقلي الثاني`;

  document.querySelectorAll('.tabbar__item').forEach((a) => {
    const tabOf = { dev: role === 'developer' ? 'dev' : 'chats', join: 'org', structure: 'mind', branch: 'mind', folder: 'mind', group: 'chats', points: 'staff', reports: 'staff', ...(role ? { home: 'chats' } : {}) };
    const active = a.dataset.route === (tabOf[name] || (routes[name] ? name : 'home'));
    a.classList.toggle('is-active', active);
    if (active) a.setAttribute('aria-current', 'page'); else a.removeAttribute('aria-current');
  });

  current = screen;
  floaterRoute = routes[name] ? name : 'home';
  syncFloater();
  await screen.mount(view);
  // إن انتقل المستخدم لشاشة أخرى أثناء التحميل نُنهي هذه
  if (myNav !== navId && current !== screen) screen.unmount?.();
}

// ---- تثبيت التطبيق: المتصفح يعرض فرصة التثبيت مرة عند الفتح، نحتفظ بها لزر "ثبّت التطبيق" ----
window.addEventListener('beforeinstallprompt', (e) => {
  e.preventDefault();
  window.__installPrompt = e;
  window.dispatchEvent(new Event('sm:installable'));
});
window.addEventListener('appinstalled', () => { window.__installPrompt = null; });

// ---- المساعد الطافي داخل التطبيق ----
let floaterRoute = 'home';
// تطبيق مؤسسة: لا مساعد مرسومة ولا مساعد طافية
const noCompanion = true;
// لا تطفو فوق شاشات المحادثة (الرئيسية والمجموعة)
// كرة المساعد الطافي: عند رئيس القسم في كل الشاشات عدا شاشة المساعد
// لا تطفو فوق شاشة المساعد ولا الإعدادات (تغطي أزرارها)
const syncFloater = () => setOrbVisible((role === 'manager' || (role === 'employee' && !!groupBranch()?.perms?.assistant)) && floaterRoute !== 'home' && floaterRoute !== 'settings');
// بلا مساعد: تبويب "المحادثة"، والشاشة الرئيسية بلا شريط عنوان (رأس المحادثة يكفي)
// تبويب "الموظفين" يظهر للمدير فقط (الصلاحية الفعلية تفرضها قاعدة البيانات)
function applyRole(next) {
  const changed = (next || null) !== role;
  role = next || null;
  const tab = document.querySelector('.tabbar__item[data-route="staff"]');
  if (tab) tab.hidden = role !== 'manager';
  for (const r of ['group', 'chats', 'tasks']) {
    const t = document.querySelector(`.tabbar__item[data-route="${r}"]`);
    if (t) t.hidden = !role || role === 'developer';
  }
  const devTab = document.querySelector('.tabbar__item[data-route="dev"]');
  if (devTab) devTab.hidden = role !== 'developer';
  // الموظف لا يرى المساعد ولا العقل ولا المجلد؛ ورئيس القسم يجد المساعد كرة في المحادثات
  // المجلد صار كلمة داخل تبويب العقل (لا تبويب خاصاً)
  for (const r of ['home', 'mind']) {
    const t = document.querySelector(`.tabbar__item[data-route="${r}"]`);
    if (t) t.hidden = role === 'employee' || role === 'developer' || (r === 'home' && role === 'manager');
  }
  syncMindTab();
  document.body.classList.toggle('is-employee', role === 'employee');
  if (changed) applyNoCompanion();
  syncFloater();
  if (changed && current) navigate();
  // عضو في المؤسسة: نستلم رسائل المجموعة ما دام التطبيق مفتوحاً، في أي شاشة
  if (role) startGroupSync().then(() => { refreshBadge(); if (role === 'manager') { scanSoon(); enrichSoon(); } }).catch(() => {});
}

// تبويب العقل عند رئيس القسم: يفتح آخر عرض اختاره (الأقسام أو عقل المؤسسة)
function syncMindTab() {
  const t = document.querySelector('.tabbar__item[data-route="mind"]');
  if (!t) return;
  let view = 'structure';
  try { view = localStorage.getItem('sm-mind-view') || 'structure'; } catch { /* لا شيء */ }
  const p = groupBranch()?.perms || {};
  const official = role === 'employee' ? (view === 'mind' && p.mind ? 'mind' : p.sections ? 'branch' : p.mind ? 'mind' : null) : null;
  t.setAttribute('href', role === 'manager' ? `#/${view === 'mind' ? 'mind' : 'structure'}` : role === 'employee' ? `#/${official || 'branch'}` : '#/mind');
  // المسؤول: يظهر له تبويب العقل إن سمح له رئيس القسم بالأقسام أو بعقل المؤسسة
  if (role === 'employee') t.hidden = !official;
  syncFloater();
}
groupEvents.addEventListener('branch', syncMindTab);
window.addEventListener('sm:mindview', syncMindTab);

// عدد رسائل المجموعة غير المقروءة على التبويب
// المهام: الجديدة عليّ، وما لم يُنشر فيه منذ ١٢ ساعة مما أرسلتُه
async function refreshTaskBadge() {
  const badge = document.querySelector('.tabbar__item[data-route="tasks"] .tabbar__badge');
  if (!badge || !role) return;
  const { unseenCount } = await import('./tasks.js');
  const n = await unseenCount().catch(() => 0);
  badge.textContent = n > 99 ? '99+' : String(n);
  badge.hidden = !n;
}
import('./tasks.js').then((t) => t.taskEvents.addEventListener('change', refreshTaskBadge));
groupEvents.addEventListener('members', refreshTaskBadge);

async function refreshBadge() {
  // تبويب المحادثات يحمل عدّاد الكروبات كلها (أعمال وأقسام ومحادثات) مع المهام غير المقروءة
  for (const [route, kind] of [['chats', null]]) {
    const badge = document.querySelector(`.tabbar__item[data-route="${route}"] .tabbar__badge`);
    if (!badge) continue;
    const tasksN = role ? await (await import('./tasks.js')).unseenCount().catch(() => 0) : 0;
    const n = (await unreadCount(kind).catch(() => 0)) + tasksN;
    badge.textContent = n > 99 ? '99+' : String(n);
    badge.hidden = !n;
  }
}
groupEvents.addEventListener('message', refreshBadge);
groupEvents.addEventListener('archive', refreshBadge);
// صوت للرسائل الواردة الحديثة فقط (لا للرسائل المرسلة من هذا الجهاز ولا للقديمة عند التحميل)، مرة كل ثانيتين
let lastMsgChime = 0;
groupEvents.addEventListener('message', async (e) => {
  const m = e.detail?.msg;
  if (!m || m.mine || !role) return;
  if (Date.now() - (m.sentAt || 0) > 60000) return;
  if (Date.now() - lastMsgChime < 2000) return;
  lastMsgChime = Date.now();
  (await import('./sound.js')).chime();
});
groupEvents.addEventListener('seen', refreshBadge);
// مهمة جديدة: صوت + تحديث الشارة. وتغيّر المهام (قراءة أو وصول) يحدّث الشارة
window.addEventListener('sm:task-new', async () => {
  (await import('./sound.js')).chime();
  refreshBadge();
});
import('./tasks.js').then((t) => t.taskEvents.addEventListener('change', refreshBadge));

// المظهر: ألوان موحّدة من متغيّرات :root، ولون التمييز من الإعدادات (يشمل التطبيق كله)
async function applyTheme() {
  document.body.classList.add('theme-wa');
  document.querySelector('meta[name="theme-color"]')?.setAttribute('content', '#071a14');
  await applyPalette(getSetting);
}
function applyNoCompanion() {
  document.body.classList.toggle('no-companion', noCompanion);
  applyTheme();
  const tab = document.querySelector('.tabbar__item[data-route="home"]');
  if (tab) {
    tab.querySelector('.tabbar__icon').textContent = noCompanion ? '💬' : '✦';
    // في المؤسسة "المحادثات" تبويب للمجموعات، فالذكاء يُسمى "المساعد"
    tab.querySelector('span:last-child').textContent = 'المساعد';
  }
}

// الدور المحفوظ يُقرأ قبل أول توجيه، وإلا فتح التطبيق على «المؤسسة» بدل المحادثات
const roleReady = (async () => {
  applyRole(await getSetting('orgRole', null));
  applyNoCompanion();
})().catch(() => {});

// الإعدادات تُعلن عن تغييراتها فنحدّث المساعد الطافي فوراً
window.addEventListener('sm:setting', (e) => {
  const { key, value } = e.detail;
  if (key === 'orgRole') applyRole(value);
});

window.addEventListener('hashchange', navigate);
// وصلنا هنا = حُمّلت كل الملفات؛ فحص الإقلاع لا ينتظر الشاشة الأولى (قد تنتظر الإنترنت)
window.__appReady = true;
// الدخول العادي بالبصمة داخل تطبيق الهاتف (بعد أول دخول بالإنترنت)
import('./app-lock.js').then((m) => m.lockIfNeeded()).catch(() => {});
loadCategories().catch(() => {}).then(navigate);

// ---- التذكيرات: نفحصها عند الفتح وكل نصف دقيقة ----
function notice(text) {
  const el = Object.assign(document.createElement('div'), { className: 'toast toast--info', role: 'status' });
  el.textContent = `⏰ ${text} (المس للإغلاق)`;
  el.addEventListener('click', () => el.remove());
  document.body.append(el);
}
const tickReminders = () => {
  checkReminders((r) => notice(r.text)).catch(() => {});
  // مهام أرسلتُها ولم يُنشر فيها منذ ١٢ ساعة: ملاحظة «لم ينشر حتى الآن»
  if (role) import('./tasks.js').then((t) => t.checkSilent((txt) => notice(`📌 ${txt}`))).then(refreshTaskBadge).catch(() => {});
  // تذكير رئيس القسم بنسخة الهيكل كل أسبوع (مرة كل جلسة تقريباً، لا يكرر إن لم تُحفظ نسخة)
  if (role === 'manager' && !sessionStorage.getItem('sm-struct-remind')) {
    import('./org-backup.js').then((b) => b.structureBackupStatus()).then((s) => {
      if (s.needsReminder) { sessionStorage.setItem('sm-struct-remind', '1'); notice('تذكير: احفظ نسخة احتياطية للهيكل من الإعدادات ← النسخ الاحتياطي.'); }
    }).catch(() => {});
  }
};
tickReminders();
setInterval(tickReminders, 30_000);
document.addEventListener('visibilitychange', () => { if (!document.hidden) tickReminders(); });

// أي خطأ غير متوقع يظهر كشريط صغير بدل أن يتعطل التطبيق بصمت
function toast(msg) {
  let el = document.getElementById('toast');
  if (!el) {
    el = Object.assign(document.createElement('div'), { id: 'toast', className: 'toast', role: 'alert' });
    el.addEventListener('click', () => el.remove());
    document.body.append(el);
  }
  el.textContent = `حدث خطأ: ${msg} (المس للإغلاق)`;
}
window.addEventListener('error', (e) => { if (e.message && !gpuLost(e.message)) toast(e.message); });
// فقدان اتصال كرت الشاشة (WebGPU) يتعافى منه الذكاء على الجهاز بنفسه، فلا نزعج المستخدم به
const gpuLost = (m) => /external Instance reference|Instance reference no longer|device (was |is )?lost/i.test(m || '');
window.addEventListener('unhandledrejection', (e) => {
  const msg = e.reason?.message || String(e.reason);
  if (gpuLost(msg)) { e.preventDefault(); console.warn('WebGPU:', msg); return; }
  toast(msg);
});

// الذكاء على الجهاز: نحفظ مكتبته مسبقاً وأنت متصل (ليعمل دون إنترنت)، ونجهّزه إن كان هو المستخدم دائماً
setTimeout(async () => {
  if (role === 'employee' || !(await getSetting('localModel', ''))) return;
  const { warmUpLocal, prefetchRuntime } = await import('./local-ai.js');
  await prefetchRuntime();
  if (await getSetting('aiMode', 'auto') === 'local' || !navigator.onLine) warmUpLocal();
}, 6000);

// لقطة يومية على الجهاز (لا شيء يغادره)
autoSnapshot().catch((err) => console.warn('snapshot:', err));

// ---- التحديث: يظهر "تحديث متاح"، والمستخدم يضغط فيتحدث فوراً ----
function showUpdate(worker) {
  if (document.getElementById('update-bar')) return;
  const bar = Object.assign(document.createElement('div'), { id: 'update-bar', className: 'update-bar', role: 'status' });
  bar.innerHTML = '<span>يتوفر تحديث جديد للتطبيق</span><button type="button" class="text-btn" id="update-now">تحديث الآن</button><button type="button" class="text-btn text-btn--muted" id="update-later">لاحقاً</button>';
  document.body.append(bar);
  bar.querySelector('#update-now').addEventListener('click', () => {
    bar.querySelector('#update-now').textContent = 'جارٍ التحديث…';
    worker.postMessage('SKIP_WAITING');
  });
  bar.querySelector('#update-later').addEventListener('click', () => bar.remove());
}
// للإعدادات: فحص يدوي للتحديث
window.__checkUpdate = async () => {
  const reg = await navigator.serviceWorker?.getRegistration();
  if (!reg) return 'none';
  await reg.update();
  if (reg.waiting) { showUpdate(reg.waiting); return 'found'; }
  if (reg.installing) return 'installing';
  return 'latest';
};

if ('serviceWorker' in navigator) {
  let reloading = false;
  // حين تتسلم النسخة الجديدة نعيد التحميل مرة واحدة
  navigator.serviceWorker.addEventListener('controllerchange', () => {
    if (reloading) return;
    reloading = true;
    location.reload();
  });
  window.addEventListener('load', async () => {
    if (IS_BUNDLED) return; // داخل الـ APK الملفات محلية، ولا تحتاج عامل خدمة
    try {
      const reg = await navigator.serviceWorker.register('./sw.js');
      const watch = (w) => w?.addEventListener('statechange', () => {
        if (w.state === 'installed' && navigator.serviceWorker.controller) showUpdate(w);
      });
      if (reg.waiting && navigator.serviceWorker.controller) showUpdate(reg.waiting);
      watch(reg.installing);
      reg.addEventListener('updatefound', () => watch(reg.installing));
      // نفحص عند العودة إلى التطبيق، وكل نصف ساعة
      const check = () => reg.update().catch(() => {});
      document.addEventListener('visibilitychange', () => { if (!document.hidden) check(); });
      setInterval(check, 30 * 60 * 1000);
    } catch (err) { console.warn('SW:', err); }
  });
}

// نسخة التجربة: علامة واضحة حتى لا تُخلط بالنسخة الحقيقية
if (IS_DEV) {
  document.body.classList.add('is-dev');
  document.title = `🧪 ${document.title}`;
  const tag = Object.assign(document.createElement('div'), { className: 'dev-tag', textContent: 'نسخة تجريبية' });
  document.body.append(tag);
}

// الصندوق الصادر: يُرسل التغييرات المعلقة عند عودة الشبكة الداخلية
import('./outbox.js').catch(() => {});

// التحديث الضمني (A108، داخل تطبيق الأندرويد فقط): فحص في الخلفية، وسطر صغير بعد تطبيق تحديث
import('./app-update.js').then((u) => {
  const v = u.justUpdated();
  if (v) {
    const el = Object.assign(document.createElement('div'), { className: 'toast toast--info', role: 'status' });
    el.textContent = `تم تحديث التطبيق إلى الإصدار ${v} ✓`;
    el.addEventListener('click', () => el.remove());
    document.body.append(el);
    setTimeout(() => el.remove(), 5000);
  }
  u.startSilentUpdates();
}).catch(() => {});
