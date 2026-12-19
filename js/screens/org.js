// شاشة المؤسسة: الدخول، وإنشاء المؤسسة (المدير)، والانضمام بدعوة (الموظف)
import { PUBLIC_BASE, IS_DEV } from '../env.js';
import { getSetting, setSetting, deleteSetting } from '../storage.js';
import { canUpdateApp, startAppUpdate } from '../app-update.js';
import {
  cloudConfig, clearCloudConfig, session, signInWithFirebase, registerWithFirebase, firebaseIdentity, signOut, createOrg, fetchServerUrl,
  readInvite, joinWithInvite, orgExists, sendReset,
} from '../cloud.js';
import { lanOn, ensureLanSession, lanLinkFirebase } from '../lan.js';
import { addTopbarBack } from '../topbar-back.js';

export const title = 'المؤسسة';

const esc = (s) => String(s ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

let alive = false;
let removeBack = null;

export async function mount(root) {
  alive = true;
  const params = new URLSearchParams(location.hash.split('?')[1] || '');
  if (location.hash.startsWith('#/join')) return renderJoin(root, params);
  root.innerHTML = '<p class="muted org-wait">لحظة…</p>';
  let cfg = null, s = null, err = null;
  const pendingFirebase = await getSetting('firebaseBootstrap', false);
  // داخل التطبيق (لا على شاشة الدخول الأولى): زر رجوع في الشريط العلوي
  if (pendingFirebase || await getSetting('orgRole', '')) { removeBack?.(); removeBack = addTopbarBack(); }
  let netMode = await getSetting('netMode', 'internet');
  try {
    cfg = await cloudConfig();
    // التطبيق مفتوح من خادم المؤسسة نفسه: Firebase للهوية فقط، وكل البيانات عبر هذا الخادم
    if (await getSetting('servedByOrgServer', false) && netMode !== 'lan') {
      await setSetting('netMode', 'lan');
      if (!(await getSetting('netServer', ''))) await setSetting('netServer', location.origin);
      netMode = 'lan';
    }
    if (pendingFirebase) {
      const identity = cfg ? await firebaseIdentity() : null;
      // الخادم صار متاحاً (الهاتف على شبكة المؤسسة): نفتح جلسته ونعرض الحساب بدل شاشة الانتظار
      let linked = false;
      if (identity && netMode === 'lan') {
        try { await ensureLanSession(); linked = true; } catch (e) {
          if (e?.code === 'auth') { if (!alive) return; return renderLinkAccount(root, e.message); }
        }
      }
      if (identity && !linked) {
        if (!alive) return;
        return renderFirebasePending(root, identity);
      }
      await deleteSetting('firebaseBootstrap');
    }
    s = (cfg || netMode === 'lan') ? await session() : null;
  } catch (e) { err = e; }
  if (!alive) return;
  if (!cfg) return renderSetup(root);
  if (s?.member) return renderAccount(root, s);
  // مع الخادم: هوية Firebase موجودة والحساب غير مربوط بعد ← خطوة الربط مباشرة بدل الدخول من جديد
  if (netMode === 'lan' && !err && !(await getSetting('lanToken', ''))) {
    const identity = await firebaseIdentity().catch(() => null);
    if (!alive) return;
    if (identity) return renderLinkAccount(root);
  }
  if (s?.user) return renderStranger(root);
  return renderLogin(root, err, !!cfg);
}

export function unmount() { alive = false; removeBack?.(); removeBack = null; }

// ---- عناصر مشتركة ----
const field = (id, label, attrs = '') => `
  <label class="org-field"><span>${label}</span><input id="${id}" ${attrs}></label>`;
const pwField = (id, label) => field(id, label, 'type="password" autocomplete="new-password" minlength="8" dir="ltr"');
const userField = (id, label = 'اسم المستخدم (بالإنجليزية)', value = '', readonly = false) =>
  field(id, label, `type="text" dir="ltr" autocapitalize="none" autocomplete="username" spellcheck="false" value="${esc(value)}" ${readonly ? 'readonly' : ''}`);

function busyButton(btn, fn) {
  return async (e) => {
    e?.preventDefault?.();
    if (btn.disabled) return;
    const label = btn.textContent;
    btn.disabled = true;
    btn.textContent = 'لحظة…';
    try { await fn(); } finally { if (btn.isConnected) { btn.disabled = false; btn.textContent = label; } }
  };
}
const setMsg = (el, text, ok = false) => { el.textContent = text; el.className = `status ${ok ? 'status--ok' : 'status--err'}`; };
// هل يرد خادم المؤسسة على هذا العنوان خلال ثانيتين ونصف؟
async function reachable(base) {
  const ctrl = new AbortController();
  const timer = setTimeout(() => ctrl.abort(), 2500);
  try { return (await fetch(`${base}/health`, { cache: 'no-store', signal: ctrl.signal })).ok; }
  catch { return false; }
  finally { clearTimeout(timer); }
}
const reload = () => window.dispatchEvent(new HashChangeEvent('hashchange'));

// ---- قواعد الحماية: نسخها من التطبيق نفسه (أسهل من GitHub على الجوال) ----
const rulesBox = (lead = '') => `
  <div class="org-rules">
    <p>${lead}<b>قواعد الحماية:</b> انسخها والصقها في Firebase ← Firestore Database ← Rules، ثم اضغط Publish.</p>
    <button type="button" class="btn btn--ghost" id="copy-rules">📋 نسخ قواعد الحماية</button>
    <p class="status" id="rules-msg" role="status"></p>
    <textarea id="rules-text" class="org-rules__text" dir="ltr" readonly hidden></textarea>
  </div>`;
function bindRulesBox(root) {
  root.querySelector('#copy-rules').addEventListener('click', async () => {
    const msg = root.querySelector('#rules-msg');
    const box = root.querySelector('#rules-text');
    try {
      const text = await (await fetch('firebase/firestore.rules', { cache: 'no-cache' })).text();
      if (!/service cloud\.firestore/.test(text)) throw new Error();
      box.value = text;
      // رقم الإصدار والمشروع: حتى لا تُلصق قواعد قديمة أو في مشروع آخر (مثل مشروع النسخة الأساسية)
      const ver = text.match(/إصدار القواعد:\s*(\d+)/)?.[1] || '؟';
      const project = (await cloudConfig())?.projectId || 'المربوط بهذه النسخة';
      try {
        await navigator.clipboard.writeText(text);
        setMsg(msg, `نُسخت قواعد الإصدار ${ver} ✓ الصقها في Firebase في المشروع «${project}» تحديداً، ثم Publish.`, true);
      } catch {
        // النسخ التلقائي غير مسموح: نعرض النص محدداً لينسخه يدوياً
        box.hidden = false;
        box.focus(); box.select();
        setMsg(msg, `حدّد النص أدناه كله وانسخه (الإصدار ${ver})، والصقه في المشروع «${project}».`, true);
      }
    } catch { setMsg(msg, 'تعذّر جلب القواعد. تحقق من الإنترنت.'); }
  });
}

// ---- أول مرة: لا مؤسسة على هذا الجهاز ----
function renderSetup(root) {
  // لا واجهة لربط المؤسسة: إعداد الدخول يأتي مع التطبيق نفسه. إن تعذّر تحميله نعرض تنبيهاً وزر إعادة المحاولة فقط
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">⚠️</div>
        <h2>تعذّر تحميل إعداد الدخول</h2>
        <p class="muted">تحقق من اتصال الإنترنت ثم أعد المحاولة.</p>
      </div>
      <button type="button" class="btn org-wide" id="cfg-retry">إعادة المحاولة</button>
    </div>`;
  root.querySelector('#cfg-retry').addEventListener('click', () => reload());
}

function renderFirebasePending(root, identity) {
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">✓</div>
        <h2>تم التحقق من الهوية</h2>
        <p class="muted">تم تسجيل الدخول عبر Firebase${identity.user.email ? ` باسم <b dir="ltr">${esc(identity.user.email)}</b>` : ''}.</p>
      </div>
      <section class="card org-form">
        <p class="muted">دخولك محفوظ على هذا الهاتف. تُحمّل بيانات المؤسسة تلقائياً عندما يتصل الهاتف بشبكة المؤسسة.</p>
        <button type="button" class="btn org-wide" id="firebase-continue">متابعة إلى التطبيق</button>
      </section>
    </div>`;
  root.querySelector('#firebase-continue').addEventListener('click', () => { location.hash = '#/home'; });
}

// هوية Firebase صحيحة لكن الحساب غير مربوط بخادم المؤسسة: يُدخل اسم المستخدم ورمز الربط من المدير (مرة واحدة)
function renderLinkAccount(root, message = '') {
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">🔗</div>
        <h2>ربط حسابك بخادم المؤسسة</h2>
        <p class="muted">تم التحقق من هويتك. اكتب رمز الربط الذي أعطاك إياه المسؤول لتبدأ مزامنة بياناتك. يمكنك أيضاً كتابته لاحقاً من الإعدادات ← الشبكة.</p>
      </div>
      <form class="card org-form" id="link-form">
        ${message ? `<p class="status status--err">${esc(message)}</p>` : ''}
        ${field('lk-code', 'رمز الربط', 'type="text" dir="ltr" autocapitalize="characters" autocomplete="one-time-code" spellcheck="false" required')}
        <button class="btn" id="lk-go" type="submit">ربط الحساب</button>
        <p class="status" id="lk-msg" role="status"></p>
        <div class="row"><a class="link-btn" href="#/chats">لاحقاً: إلى التطبيق</a><button type="button" class="link-btn" id="lk-out">الدخول بحساب آخر</button></div>
      </form>
    </div>`;
  const btn = root.querySelector('#lk-go');
  root.querySelector('#link-form').addEventListener('submit', busyButton(btn, async () => {
    const msg = root.querySelector('#lk-msg');
    try {
      await lanLinkFirebase('', root.querySelector('#lk-code').value);
      const s = await session();
      if (!s?.member) { setMsg(msg, 'رُبط الحساب، لكن تعذّر فتح الجلسة. تحقق من الاتصال بخادم المؤسسة.'); return; }
      location.hash = '#/chats';
    } catch (e) { setMsg(msg, e.message); }
  }));
  root.querySelector('#lk-out').addEventListener('click', async () => { await signOut(); reload(); });
}

// رقم إصدار نسخة الويب المعروضة (يُقرأ من sw.js)، ليعرف المستخدم هل وصله التحديث
async function showVersion(el) {
  if (!el) return;
  try {
    const text = await (await fetch('sw.js', { cache: 'no-store' })).text();
    const v = /const VERSION = (\d+)/.exec(text)?.[1];
    if (v && el.isConnected) el.textContent = `الإصدار ${v}`;
  } catch { /* لا شيء */ }
}

// ---- الدخول (أو إنشاء المؤسسة إن لم تُنشأ بعد) ----
async function renderLogin(root, err, firebaseAvailable = true) {
  let exists = true;
  const viaServer = await lanOn().catch(() => false);
  // مع خادم المؤسسة لا ننشئ مؤسسة على Firebase: المؤسسة موجودة على الخادم
  if (firebaseAvailable && !viaServer) {
    try { exists = await orgExists(); } catch (e) { err ||= e; }
  }
  if (!alive) return;
  // واجهة الدخول: الكرة تتنفس مع ضوء خلفي، وبطاقة زجاجية للنموذج (الاختيار B)
  const hero = exists ? `
      <div class="auth-hero" aria-hidden="true">
        <div class="auth-glow"></div>
        <div class="auth-orb"><svg width="46" height="46" viewBox="0 0 24 24" fill="none" stroke="#f0fff7" stroke-width="1.6"><path d="M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9z"/><path d="M19 17l.7 1.8L21.5 19.5l-1.8.7L19 22l-.7-1.8-1.8-.7 1.8-.7z"/></svg></div>
        <h2 class="auth-title">قسم الاتصالات</h2>
        <p class="auth-sub">مساعدك الذكي الخاص بالمؤسسة</p>
      </div>` : `
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">🔐</div>
        <h2>إنشاء المؤسسة</h2>
        <p class="muted">أنت أول من يدخل: ستصبح مدير المؤسسة، ولا يمكن لغيرك إنشاء مؤسسة أخرى هنا.</p>
      </div>`;
  root.innerHTML = `
    <div class="org${exists ? ' auth' : ''}">
      ${hero}
      ${err ? `<p class="status status--err">${esc(err.message)}</p>` : ''}
      <form class="card org-form${exists ? ' auth-card' : ''}" id="login-form">
        ${exists ? '<h3 class="auth-h">تسجيل الدخول</h3>' : ''}
        <p class="muted">الدخول الأول يحتاج الإنترنت. بعده يعمل التطبيق على شبكة المؤسسة دون إنترنت.</p>
        ${userField('li-user', 'البريد (لرئيس القسم بعد ربطه) أو اسم المستخدم')}
        ${field('li-pass', 'كلمة المرور', 'type="password" autocomplete="current-password" dir="ltr" required')}
        <label class="pw-show"><input type="checkbox" id="li-show"><span>إظهار كلمة المرور</span></label>
        <div id="li-key-wrap" hidden>${field('li-key', 'مفتاح Gemini (للمدير فقط، يُحفظ على هذا الجهاز)', 'type="password" autocomplete="off" dir="ltr"')}</div>
        <button class="btn" id="li-go" type="submit">دخول</button>
        <button type="button" class="auth-bio" id="li-bio">الدخول بالبصمة</button>
        <p class="status" id="li-msg" role="status"></p>
        <p class="status" id="li-hint" role="status" hidden></p>
        <div class="row"><button type="button" class="link-btn" id="li-reg">تسجيل حساب جديد</button><button type="button" class="link-btn" id="li-act">لديّ مفتاح تفعيل</button><button type="button" class="link-btn" id="li-forgot">نسيت كلمة المرور؟</button><button type="button" class="link-btn" id="li-hintbtn">تلميح كلمة المرور</button></div>
      </form>
      ${exists ? `<form class="card org-form auth-card" id="reg-form" hidden>
        <h3 class="auth-h">تسجيل حساب جديد</h3>
        <p class="muted">اكتب اسم المستخدم الذي أرسله إليك المسؤول، واختر كلمة مرورك بنفسك. التسجيل يحتاج الإنترنت مرة واحدة.</p>
        ${userField('rg-user', 'اسم المستخدم (من المسؤول)')}
        ${pwField('rg-pass', 'كلمة المرور (٨ أحرف على الأقل)')}
        ${pwField('rg-pass2', 'أعد كتابة كلمة المرور')}
        <label class="pw-show"><input type="checkbox" id="rg-show"><span>إظهار كلمة المرور</span></label>
        <button class="btn" id="rg-go" type="submit">تسجيل</button>
        <p class="status" id="rg-msg" role="status"></p>
        <div class="row"><button type="button" class="link-btn" id="rg-back">لديّ حساب: تسجيل الدخول</button></div>
      </form>` : ''}
      ${exists && IS_DEV ? '<div class="dev-login"><button type="button" class="dev-login__btn" id="dev-btn" aria-label="أدوات المطوّر: الدخول بحساب تجريبي">DEV</button><div class="dev-login__list" id="dev-list" hidden></div></div>' : ''}
      <form class="card org-form" id="new-form" ${exists ? 'hidden' : ''}>
        ${field('no-org', 'اسم المؤسسة', 'type="text" required maxlength="80"')}
        ${field('no-name', 'اسمك (يظهر للموظفين)', 'type="text" required maxlength="60"')}
        ${userField('no-user')}
        ${pwField('no-pass', 'كلمة المرور (٨ أحرف على الأقل)')}
        ${pwField('no-pass2', 'أعد كتابة كلمة المرور')}
        ${field('no-hint', 'تلميح لكلمة المرور (اختياري، على هذا الجهاز فقط، لا تكتب الكلمة نفسها)', 'type="text" maxlength="120"')}
        <button class="btn" id="no-go" type="submit">إنشاء المؤسسة وحساب المدير</button>
        <p class="status" id="no-msg" role="status"></p>
      </form>
      ${canUpdateApp() ? '<p class="org-foot"><button type="button" class="link-btn" id="org-update">⬇️ تحديث التطبيق</button></p>' : ''}
      <p class="org-foot"><button type="button" class="link-btn" id="unlink">فصل هذا الجهاز عن المؤسسة</button></p>
      <p class="org-foot muted" id="org-ver"></p>
    </div>`;

  const liBtn = root.querySelector('#li-go');
  // دعوات Firebase القديمة لا تُستعمل مع الخادم: الربط فيه برمز يصدره المدير بعد الدخول
  root.querySelector('#li-act').hidden = viaServer;
  showVersion(root.querySelector('#org-ver'));
  // التحديث هنا لأن الإعدادات مقفلة قبل التسجيل
  root.querySelector('#org-update')?.addEventListener('click', (e) => {
    const b = e.currentTarget;
    const msg = root.querySelector('#li-msg');
    b.disabled = true;
    const off = startAppUpdate((ev) => {
      if (ev.type === 'uptodate') { setMsg(msg, `التطبيق محدّث (الإصدار ${ev.version}) ✓`, true); b.disabled = false; off(); }
      else if (ev.type === 'start') setMsg(msg, `جارٍ تنزيل التحديث ${ev.version} (${ev.total} ملف)…`, true);
      else if (ev.type === 'progress') setMsg(msg, `جارٍ التنزيل… ${ev.done} من ${ev.total}`, true);
      else if (ev.type === 'done') { setMsg(msg, `تم التحديث إلى ${ev.version}. يُعاد تحميل التطبيق…`, true); off(); }
      else if (ev.type === 'error') { setMsg(msg, ev.message); b.disabled = false; off(); }
    });
  });
  // مبدّل الأدوار (نسخة التجربة فقط): الأيقونة تعرض الحسابات التجريبية، والضغط على أحدها يدخل مباشرة
  if (IS_DEV) {
    const btn = root.querySelector('#dev-btn');
    const list = root.querySelector('#dev-list');
    btn?.addEventListener('click', async () => {
      if (!list.hidden) { list.hidden = true; return; }
      const { devAccounts, switchTo } = await import('../dev-tools.js');
      const acc = await devAccounts();
      const all = acc ? [{ ...acc.manager, role: 'المدير' }, ...acc.people.map((p) => ({ ...p, role: p.label || 'موظف' }))] : [];
      list.innerHTML = all.length
        ? all.map((a, i) => `<button type="button" class="dev-login__who" data-i="${i}"><span class="dev-login__av" aria-hidden="true">${esc(String(a.name || '؟').trim().charAt(0))}</span><span class="dev-login__txt"><b>${esc(a.name)}</b><small dir="ltr">${esc(a.username)} · ${a.role}</small></span></button>`).join('')
        : '<p class="muted">أنشئ المؤسسة التجريبية أولاً من إعدادات نسخة التجربة.</p>';
      list.hidden = false;
      list.querySelectorAll('[data-i]').forEach((b) => b.addEventListener('click', async () => {
        b.disabled = true;
        try { await switchTo(all[Number(b.dataset.i)]); } catch (e) { setMsg(root.querySelector('#li-msg'), e.message); b.disabled = false; }
      }));
    });
  }
  root.querySelector('#li-show')?.addEventListener('change', (e) => { root.querySelector('#li-pass').type = e.target.checked ? 'text' : 'password'; });
  root.querySelector('#li-bio')?.addEventListener('click', () => setMsg(root.querySelector('#li-msg'), 'سجّل الدخول هنا مرة واحدة وأنت متصل بالإنترنت؛ بعدها يصبح الدخول العادي بالبصمة في تطبيق الهاتف دون إنترنت.', true));
  // حقل مفتاح Gemini للمدير فقط: لا يظهر إلا بعد أن يتأكد الخادم أن الحساب مدير (لا يُعرض لأي موظف)
  root.querySelector('#li-act')?.addEventListener('click', () => renderJoin(root, new URLSearchParams()));
  const liUser = root.querySelector('#li-user');
  const keyWrap = root.querySelector('#li-key-wrap');
  keyWrap.hidden = true;
  // بعد إثبات الهوية في Firebase (دخول أو تسجيل): عنوان الخادم، ثم الكرة الرئيسية
  const finishLogin = async (user, msgEl) => {
    const keyField = root.querySelector('#li-key');
    await setSetting('loginProvider', 'firebase');
    // عنوان خادم المؤسسة يضبطه المدير مرة في Firebase (config/app.serverUrl)؛ نقرؤه الآن ما دام الإنترنت متوفراً
    // ونحفظه على الجهاز، فلا يدخل المستخدم الإعدادات أبداً.
    let serverUrl = '';
    try { serverUrl = await fetchServerUrl(); } catch { /* يبقى العنوان المحفوظ سابقاً */ }
    if (/^https?:\/\//.test(serverUrl)) {
      const fresh = serverUrl.replace(/\/+$/, '');
      const saved = String(await getSetting('netServer', '') || '').replace(/\/+$/, '');
      // العنوان المحفوظ على الجهاز يبقى إن كان يرد وعنوان Firebase لا يرد (خادم بعنوان آخر، أو شهادة لا يثق بها
      // هذا المتصفح)؛ غير ذلك يُعتمد عنوان Firebase
      // وعلى كمبيوتر الخادم نفسه (المعاينة على localhost) يُجرَّب منفذ HTTP المحلي إن لم يرد العنوانان
      const local = /^(localhost|127\.0\.0\.1)$/.test(location.hostname) ? 'http://localhost:8081' : '';
      let pick = fresh;
      if (!(await reachable(fresh))) {
        for (const alt of [saved, local]) {
          if (alt && alt !== fresh && (await reachable(alt))) { pick = alt; break; }
        }
      }
      await setSetting('netServer', pick);
      await setSetting('netMode', 'lan');
    }
    // الهوية محفوظة: يدخل التطبيق مباشرة، والبيانات تتزامن مع الخادم متى كان الهاتف على شبكة المؤسسة
    const enterApp = async () => { await setSetting('firebaseBootstrap', true); location.hash = '#/chats'; };
    if (!(await lanOn().catch(() => false))) return enterApp();
    // مع الخادم: نبادل الهوية بجلسة خادم دائمة؛ الحساب غير المربوط يُطلب له رمز الربط من المدير
    try { await ensureLanSession(); }
    catch (e) {
      // الحساب غير مربوط بالخادم بعد (A110): يدخل التطبيق، والمزامنة بعد كتابة رمز الربط في الإعدادات ← الشبكة.
      // الحساب الموقوف يبقى خارج التطبيق برسالته.
      if (e && e.code === 'auth' && !e.unlinked) { setMsg(msgEl, e.message); return; }
      // الخادم غير متاح الآن (الهاتف خارج شبكة المؤسسة): ندخل، وتُفتح جلسة الخادم تلقائياً عند الوصول إليه
      return enterApp();
    }
    const s = await session().catch(() => null);
    if (!s) return enterApp();
    if (!s?.member) return enterApp();
    if (s?.member?.role === 'manager') {
      // حساب المدير بلا مفتاح على هذا الجهاز: نطلبه الآن (بعد التحقق من الدور)
      await setSetting('managerUser', user);
      if (keyField.value.trim()) await setSetting('geminiApiKey', keyField.value.trim());
      // حساب المدير بلا مفتاح على هذا الجهاز: لا نفتح الشاشات قبل أن يُدخله
      if (!(await getSetting('geminiApiKey', ''))) {
        keyWrap.hidden = false;
        keyField.required = true;
        setMsg(msgEl, 'أدخل مفتاح Gemini لحساب المدير لتكمل. يُحفظ على هذا الجهاز فقط.');
        return;
      }
    }
    // الجميع يبدأ من الكرة الرئيسية
    location.hash = '#/chats';
  };
  root.querySelector('#login-form').addEventListener('submit', busyButton(liBtn, async () => {
    const user = liUser.value.trim();
    try {
      // لوحة مفاتيح عربية: حرف عربي في البريد أو اسم المستخدم (مثل ح مكان p) يجعل الدخول يفشل دون سبب ظاهر
      if (/[\u0600-\u06FF]/.test(user)) { setMsg(root.querySelector('#li-msg'), 'البريد أو اسم المستخدم فيه حرف عربي. حوّل لوحة المفاتيح إلى الإنجليزية وأعد كتابته.'); liUser.focus(); return; }
      const password = root.querySelector('#li-pass').value;
      await signInWithFirebase(user, password);
      await finishLogin(user, root.querySelector('#li-msg'));
    } catch (e) {
      // الدخول الأول يحتاج الإنترنت (Firebase)؛ بعده يكفي الدخول بالبصمة دون اتصال
      const offline = e?.code === 'NETWORK' || navigator.onLine === false;
      setMsg(root.querySelector('#li-msg'), offline ? 'لا يوجد اتصال بالإنترنت. الدخول أول مرة يحتاج الإنترنت؛ بعده تدخل بالبصمة دون اتصال.' : e.message);
    }
  }));

  // التسجيل (A110): المنتسب يكتب اسم المستخدم من المسؤول ويختار كلمة مروره، ثم يدخل التطبيق مباشرة
  const loginForm = root.querySelector('#login-form'), regForm = root.querySelector('#reg-form');
  const showReg = (on) => { if (!regForm) return; regForm.hidden = !on; loginForm.hidden = on; (on ? root.querySelector('#rg-user') : liUser).focus(); };
  root.querySelector('#li-reg')?.addEventListener('click', () => showReg(true));
  root.querySelector('#rg-back')?.addEventListener('click', () => showReg(false));
  root.querySelector('#rg-show')?.addEventListener('change', (e) => {
    for (const id of ['#rg-pass', '#rg-pass2']) root.querySelector(id).type = e.target.checked ? 'text' : 'password';
  });
  regForm?.addEventListener('submit', busyButton(root.querySelector('#rg-go'), async () => {
    const msg = root.querySelector('#rg-msg');
    const user = root.querySelector('#rg-user').value.trim();
    const pass = root.querySelector('#rg-pass').value;
    if (/[\u0600-\u06FF]/.test(user)) { setMsg(msg, 'اسم المستخدم فيه حرف عربي. حوّل لوحة المفاتيح إلى الإنجليزية وأعد كتابته.'); return; }
    if (user.includes('@')) { setMsg(msg, 'اكتب اسم المستخدم الذي أرسله إليك المسؤول، لا بريداً.'); return; }
    if (pass !== root.querySelector('#rg-pass2').value) { setMsg(msg, 'كلمتا المرور غير متطابقتين.'); return; }
    try {
      await registerWithFirebase(user, pass);
      await finishLogin(user, msg);
    } catch (e) {
      const offline = e?.code === 'NETWORK' || navigator.onLine === false;
      setMsg(msg, offline ? 'لا يوجد اتصال بالإنترنت. التسجيل يحتاج الإنترنت مرة واحدة.' : e.message);
    }
  }));

  // التلميح: من هذا الجهاز فقط (لا يُرفع إلى السحابة)
  root.querySelector('#li-hintbtn').addEventListener('click', async () => {
    const { getHint } = await import('../pw-hint.js');
    const u = root.querySelector('#li-user').value.trim();
    const hint = root.querySelector('#li-hint');
    if (!u) { hint.textContent = 'اكتب اسم المستخدم أولاً.'; hint.hidden = false; return; }
    const t = await getHint(u);
    hint.textContent = t ? `تلميحك: ${t}` : 'لم تضع تلميحاً لهذا الحساب على هذا الجهاز.';
    hint.hidden = false;
  });

  // الاستعادة: بالبريد لمن ربطه (رئيس القسم)، وغيره يطلب من مسؤوله رابطاً جديداً
  root.querySelector('#li-forgot').addEventListener('click', async () => {
    const msg = root.querySelector('#li-msg');
    const typed = root.querySelector('#li-user').value.trim();
    if (!typed.includes('@')) { setMsg(msg, 'إن ربطت بريدك فاكتبه في الخانة الأولى ثم اضغط «نسيت كلمة المرور» مرة أخرى. غير ذلك: اطلب من مسؤولك رابط استعادة.'); return; }
    try { await sendReset(typed); setMsg(msg, `أرسلنا رابط تغيير كلمة المرور إلى ${typed}.`, true); } catch (e) { setMsg(msg, e.message); }
  });

  const noBtn = root.querySelector('#no-go');
  root.querySelector('#new-form').addEventListener('submit', busyButton(noBtn, async () => {
    const msg = root.querySelector('#no-msg');
    const pass = root.querySelector('#no-pass').value;
    if (pass !== root.querySelector('#no-pass2').value) { setMsg(msg, 'كلمتا المرور غير متطابقتين.'); return; }
    try {
      await createOrg({
        orgName: root.querySelector('#no-org').value,
        name: root.querySelector('#no-name').value,
        username: root.querySelector('#no-user').value,
        password: pass,
      });
      const hint = root.querySelector('#no-hint')?.value || '';
      if (hint.trim()) { const { setHint } = await import('../pw-hint.js'); await setHint(root.querySelector('#no-user').value, hint).catch(() => {}); }
      location.hash = '#/structure';
    } catch (e) { setMsg(msg, e.message); }
  }));

  root.querySelector('#unlink').addEventListener('click', async () => {
    if (!confirm('يُفصل هذا الجهاز عن مشروع المؤسسة (لا يُحذف شيء من المؤسسة نفسها). متابعة؟')) return;
    await clearCloudConfig();
    reload();
  });
}

// ---- مسجّل الدخول ----
function renderAccount(root, s) {
  const manager = s.member.role === 'manager';
  const developer = s.member.role === 'developer'; // A113: للقراءة فقط
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">${manager ? '👑' : developer ? '🧭' : '👤'}</div>
        <h2>${esc(s.member.display_name)}</h2>
        <p class="muted">${manager ? 'مدير' : developer ? 'مطوّر (للقراءة فقط)' : 'موظف'} في <b>${esc(s.org?.name)}</b> · <span dir="ltr">@${esc(s.member.username)}</span></p>
      </div>
      <a class="btn org-wide" href="${developer ? '#/chats' : '#/group'}">${developer ? '🧭 نظرة المطوّر' : '💬 مجموعة المؤسسة'}</a>
      ${manager ? `<a class="btn btn--ghost org-wide" href="#/staff">المنتسبين</a>${rulesBox('عند كل تحديث للتطبيق يذكر قواعد جديدة: ')}` : ''}
      <button type="button" class="btn btn--ghost org-wide" id="logout">تسجيل الخروج</button>
    </div>`;
  if (manager) bindRulesBox(root);
  root.querySelector('#logout').addEventListener('click', async () => {
    await signOut();
    reload();
  });
}

// حساب بلا عضوية (سجّل دون دعوة)
function renderStranger(root) {
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">⛔</div>
        <h2>الحساب غير منضم</h2>
        <p class="muted">هذا الحساب ليس عضواً في المؤسسة. اطلب من المدير رابط دعوة.</p>
      </div>
      <button type="button" class="btn btn--ghost org-wide" id="logout">تسجيل الخروج</button>
    </div>`;
  root.querySelector('#logout').addEventListener('click', async () => { await signOut(); reload(); });
}

// ---- الانضمام برابط دعوة ----
// شاشة إدخال مفتاح التفعيل الذي أرسله المدير (الموظف يكتبه بيده)
function renderKeyEntry(root) {
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">🔑</div>
        <h2>تفعيل حسابك</h2>
        <p class="muted">اكتب مفتاح التفعيل الذي أرسله لك المدير، ثم تختار كلمة سرك.</p>
      </div>
      <form class="card org-form" id="key-form">
        ${field('jk-key', 'مفتاح التفعيل', 'type="text" dir="ltr" autocapitalize="characters" autocomplete="off" spellcheck="false" maxlength="16" required')}
        <button class="btn" id="jk-go" type="submit">متابعة</button>
        <p class="status" id="jk-msg" role="status"></p>
      </form>
    </div>`;
  root.querySelector('#key-form').addEventListener('submit', (e) => {
    e.preventDefault();
    const k = root.querySelector('#jk-key').value.trim().toUpperCase();
    if (!k) return setMsg(root.querySelector('#jk-msg'), 'اكتب المفتاح.');
    renderJoin(root, new URLSearchParams({ k }));
  });
}

async function renderJoin(root, params) {
  // انضم للتو: الورقة معلّقة حتى تُعرض بعد أي إعادة رسم (تغيّر الدور يعيد الشاشة، والدعوة صارت مستخدمة)
  const pending = (() => { try { return JSON.parse(sessionStorage.getItem('sm-kit') || 'null'); } catch { return null; } })();
  if (pending) { showKit(root, pending); return; }
  const typed = params.get('k');
  if (!typed) { renderKeyEntry(root); return; }
  root.innerHTML = '<p class="muted org-wait">أتحقق من المفتاح…</p>';
  let inv;
  try {
    inv = await readInvite(new URLSearchParams({ c: typed, ...(params.get('f') ? { f: params.get('f') } : {}) }));
    // دعوة صالحة وعلى الجهاز حساب آخر: نخرج منه لينضم المدعو بحسابه
    if ((await session().catch(() => null))?.user) await signOut();
  } catch (e) {
    if (!alive) return;
    root.innerHTML = `<div class="org"><div class="org-hero"><div class="org-hero__icon" aria-hidden="true">✉️</div><h2>الدعوة</h2></div>
      <p class="status status--err">${esc(e.message)}</p>
      <a class="btn btn--ghost org-wide" href="#/org">تسجيل الدخول</a></div>`;
    return;
  }
  if (!alive) return;
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">✉️</div>
        <h2>أهلاً ${esc(inv.display_name)}</h2>
        <p class="muted">دعاك المدير للانضمام إلى <b>${esc(inv.org_name)}</b>. اختر كلمة مرور لحسابك.</p>
      </div>
      <form class="card org-form" id="join-form">
        ${userField('jn-user', 'اسم المستخدم (للدخول لاحقاً)', inv.username, true)}
        ${pwField('jn-pass', 'كلمة المرور (٨ أحرف على الأقل)')}
        ${pwField('jn-pass2', 'أعد كتابة كلمة المرور')}
        ${field('jn-hint', 'تلميح لكلمة المرور (اختياري، على هذا الجهاز فقط، لا تكتب الكلمة نفسها)', 'type="text" maxlength="120"')}
        <button class="btn" id="jn-go" type="submit">انضمام</button>
        <p class="status" id="jn-msg" role="status"></p>
      </form>
      <p class="muted org-center">ملاحظاتك الشخصية تبقى على جوالك. المدير يرى اسمك فقط.</p>
    </div>`;
  const btn = root.querySelector('#jn-go');
  root.querySelector('#join-form').addEventListener('submit', busyButton(btn, async () => {
    const msg = root.querySelector('#jn-msg');
    const pass = root.querySelector('#jn-pass').value;
    if (pass !== root.querySelector('#jn-pass2').value) { setMsg(msg, 'كلمتا المرور غير متطابقتين.'); return; }
    // الورقة معلّقة قبل الانضمام: التطبيق يعيد رسم الشاشة أثناءه (تغيّر الدور)، فتُعرض الورقة في الرسم التالي
    const data = { org: inv.org_name, name: inv.display_name, username: inv.username };
    try { sessionStorage.setItem('sm-kit', JSON.stringify(data)); } catch { /* لا شيء */ }
    try {
      await joinWithInvite({ code: inv.code, username: inv.username, password: pass });
      const hint = root.querySelector('#jn-hint')?.value || '';
      if (hint.trim()) { const { setHint } = await import('../pw-hint.js'); await setHint(inv.username, hint).catch(() => {}); }
      showKit(root, data);
    } catch (e) {
      try { sessionStorage.removeItem('sm-kit'); } catch { /* لا شيء */ }
      setMsg(msg, e.message);
    }
  }));
}

function showKit(root, data) {
  const url = `${PUBLIC_BASE}#/org`;
  root.innerHTML = `
    <div class="org">
      <div class="org-hero">
        <div class="org-hero__icon" aria-hidden="true">📄</div>
        <h2>تم انضمامك ✓</h2>
        <p class="muted">احفظ <b>ورقة الدخول</b> الآن. فيها اسمك واسم دخولك ورابط التطبيق، وخانة لتكتب فيها كلمة مرورك بخط يدك. لا نحفظ كلمة المرور في الورقة.</p>
      </div>
      <div class="card org-form">
        <button class="btn" id="kit-save" type="button">حفظ الورقة كـ PDF</button>
        <p class="muted">تفتح نافذة الطباعة: اختر «حفظ كـ PDF» أو «طباعة».</p>
        <p class="status" id="kit-msg" role="status"></p>
        <button class="btn btn--ghost" id="kit-done" type="button">تم، متابعة</button>
      </div>
    </div>`;
  const msg = root.querySelector('#kit-msg');
  root.querySelector('#kit-save').addEventListener('click', async () => {
    const { openKit } = await import('../join-kit.js');
    if (!openKit({ ...data, url })) msg.textContent = 'المتصفح منع النافذة. اسمح بالنوافذ المنبثقة ثم اضغط مرة أخرى.';
  });
  root.querySelector('#kit-done').addEventListener('click', () => {
    try { sessionStorage.removeItem('sm-kit'); } catch { /* لا شيء */ }
    location.hash = '#/org';
  });
}
