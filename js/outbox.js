// الصندوق الصادر: كل تغيير يُحفظ على الجهاز أولاً، ويُرسل إلى خادم المؤسسة عند توفر الشبكة.
// كل عملية بمعرّف فريد، فلا تُطبَّق مرتين حتى لو انقطع الاتصال أثناء الإرسال.
import { getSetting, setSetting } from './storage.js';
import { lanOn, ensureLanSession, lanBase } from './lan.js';

const KEY = 'outbox';
const emit = () => window.dispatchEvent(new Event('sm:outbox'));
const uid = () => `${Date.now().toString(36)}${Math.random().toString(36).slice(2, 8)}`;

export async function pending() {
  return (await getSetting(KEY, [])) || [];
}

// يُضيف عملية إلى الصندوق (لا تُرسل فوراً إن لم تكن الشبكة الداخلية مفعّلة)
export async function enqueue(kind, data) {
  if ((await getSetting('orgRole', null)) === 'developer') return; // حساب المطوّر للقراءة فقط
  const list = await pending();
  list.push({ id: uid(), kind, data, at: Date.now() });
  await setSetting(KEY, list.slice(-500));
  emit();
  flush();
}

// عدة عمليات دفعة واحدة (مطابقة النقاط مع الخادم)
export async function enqueueMany(items) {
  if (!items.length) return;
  const list = await pending();
  const at = Date.now();
  for (const { kind, data } of items) list.push({ id: uid(), kind, data, at: data?._at || at });
  await setSetting(KEY, list.slice(-2000));
  emit();
  flush();
}

let flushing = false;
// يرسل ما في الصندوق، ويحذف ما أكّده الخادم فقط
export async function flush() {
  if (flushing) return;
  if (!(await lanOn().catch(() => false))) return;
  const token = await ensureLanSession().catch(() => ''); // جلسة الخادم الدائمة (تُبادل من Firebase أول مرة)
  if (!token || !navigator.onLine) return;
  if (!(await pending()).length) return;
  flushing = true;
  try {
    const base = await lanBase();
    // دفعات من 200 عملية (حد الخادم)، ما دام الخادم يؤكد شيئاً
    for (let round = 0; round < 50; round++) {
      const batch = (await pending()).slice(0, 200);
      if (!batch.length) break;
      const res = await fetch(`${base}/api/sync`, {
        method: 'POST',
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
        body: JSON.stringify({ ops: batch }),
        cache: 'no-store',
      });
      if (!res.ok) break;
      const { acked = [] } = await res.json();
      const done = new Set(acked);
      await setSetting(KEY, (await pending()).filter((op) => !done.has(op.id)));
      emit();
      if (done.size < batch.length) break; // عمليات رفضها الخادم تبقى للمحاولة التالية
    }
  } catch {
    // لا شبكة الآن: تبقى العمليات في الصندوق وتُعاد لاحقاً
  } finally {
    flushing = false;
  }
}

// الاتجاه المعاكس: نسحب الهيكل من الخادم إن كان أحدث من نسختنا، ولا نسحب إن بقي تغيير محلي لم يُرسل
export async function pullStructure() {
  if (!(await lanOn().catch(() => false))) return;
  const token = await ensureLanSession().catch(() => ''); // جلسة الخادم الدائمة (تُبادل من Firebase أول مرة)
  if (!token || !navigator.onLine) return;
  if ((await pending()).some((op) => op.kind === 'structure')) return; // التغيير المحلي أولاً
  try {
    const base = await lanBase();
    const res = await fetch(`${base}/api/structure`, { headers: { Authorization: `Bearer ${token}` }, cache: 'no-store' });
    if (!res.ok) return;
    const { structure } = await res.json();
    if (!structure || !structure.savedAt) {
      // الخادم بلا هيكل بعد (أول ربط): جهاز المدير يرفع نسخته الموجودة، فلا يبقى الهيكل على الجهاز وحده
      if ((await getSetting('orgRole', null)) === 'manager') {
        const local = await getSetting('orgStructure', null);
        if (local?.nodes?.length) {
          await setSetting('orgStructureAt', Date.now());
          await enqueue('structure', { ...local, savedAt: undefined });
        }
      }
      return;
    }
    const mine = Number(await getSetting('orgStructureAt', 0)) || 0;
    if (structure.savedAt <= mine) return; // نسختنا أحدث أو مساوية
    const { savedAt, savedBy, ...clean } = structure;
    await setSetting('orgStructure', clean);
    await setSetting('orgStructureAt', savedAt);
    window.dispatchEvent(new Event('sm:structure'));
  } catch {
    // لا شبكة: نبقى على نسختنا
  }
}

// ---- النقاط (A112): الخادم مصدرها؛ نطابق نسخة الجهاز معه بقاعدة «الأحدث يفوز» لكل سجل ----
const POINT_KINDS = new Set(['point', 'pointDel', 'pointsMeta', 'pointsImport']);
export async function pullPoints() {
  if ((await getSetting('orgRole', null)) !== 'manager') return; // النقاط للمدير فقط
  if (!(await lanOn().catch(() => false))) return;
  const token = await ensureLanSession().catch(() => '');
  if (!token || !navigator.onLine) return;
  const queued = await pending();
  if (queued.some((op) => op.kind === 'pointsImport')) return; // الترحيل الأول لم يُرسل بعد
  try {
    const base = await lanBase();
    const res = await fetch(`${base}/api/points`, { headers: { Authorization: `Bearer ${token}` }, cache: 'no-store' });
    if (!res.ok) return;
    const srv = await res.json();
    if (!(await getSetting('pointsServer', false))) await setSetting('pointsServer', true); // الخادم يدعم النقاط: يبدأ الإرسال الفوري
    const st = await import('./storage.js');
    const local = await st.getPoints();
    const metaKeys = st.POINTS_META_KEYS; // { orgWorks: 'works', ... }

    // أول ربط: ما في هاتف المدير يُرحَّل إلى الخادم كما هو (دون حذف شيء من الهاتف)
    if (!srv.imported) {
      const meta = {};
      for (const [key, name] of Object.entries(metaKeys)) {
        const v = await getSetting(key, undefined);
        if (v !== undefined && v !== null) meta[name] = v;
      }
      const records = local.map(({ acct: _a, ...r }) => ({ ...r, _at: r._at || r.at || Date.now() }));
      await enqueue('pointsImport', { records, meta });
      return;
    }

    const busy = new Set(queued.filter((op) => POINT_KINDS.has(op.kind)).map((op) => op.data?.id).filter(Boolean));
    const tomb = (await getSetting('pointsDeleted', {})) || {};
    const srvDeleted = srv.deleted || {};
    const byId = new Map(local.map((p) => [p.id, p]));
    const heal = []; // ما عند الجهاز أحدث من الخادم: يُرسل إليه
    let changed = false;
    for (const s of srv.records || []) {
      if (busy.has(s.id)) continue;
      const l = byId.get(s.id);
      byId.delete(s.id);
      const sAt = Number(s._at) || 0;
      if (!l) {
        if (Number(tomb[s.id]) >= sAt) heal.push({ kind: 'pointDel', data: { id: s.id, _at: Number(tomb[s.id]) } });
        else { await st.putPointLocal(s); changed = true; }
        continue;
      }
      const lAt = Number(l._at) || 0;
      if (sAt > lAt) { await st.putPointLocal(s); changed = true; } else if (lAt > sAt) { const { acct: _a, ...r } = l; heal.push({ kind: 'point', data: r }); }
    }
    // سجلات على الجهاز فقط: حُذفت على الخادم بعد آخر تعديل لها، أو لم تصله بعد
    for (const l of byId.values()) {
      if (busy.has(l.id)) continue;
      if (Number(srvDeleted[l.id]) >= (Number(l._at) || 0)) { await st.deletePointLocal(l.id); changed = true; } else { const { acct: _a, ...r } = l; heal.push({ kind: 'point', data: { ...r, _at: r._at || Date.now() } }); }
    }
    // آثار الحذف التي أكدها الخادم لا حاجة لها
    const keepTomb = Object.fromEntries(Object.entries(tomb).filter(([id]) => !(id in srvDeleted)));
    if (Object.keys(keepTomb).length !== Object.keys(tomb).length) await st.setSettingLocal('pointsDeleted', keepTomb);

    // الإعدادات: الأعمال والاعتماد التلقائي وبداية الاحتساب
    const metaAt = (await getSetting('pointsMetaAt', {})) || {};
    const srvMetaAt = srv.metaAt || {};
    const newer = {};
    for (const [key, name] of Object.entries(metaKeys)) {
      const sAt = Number(srvMetaAt[name]) || 0;
      const lAt = Number(metaAt[name]) || 0;
      if (sAt > lAt && srv.meta && name in srv.meta) {
        await st.setSettingLocal(key, srv.meta[name]);
        metaAt[name] = sAt;
        changed = true;
      } else if (lAt > sAt) newer[name] = await getSetting(key, null);
    }
    await st.setSettingLocal('pointsMetaAt', metaAt);
    if (Object.keys(newer).length) heal.push({ kind: 'pointsMeta', data: newer });

    if (heal.length) await enqueueMany(heal);
    if (changed) (await import('./points.js')).notifyPointsChanged();
  } catch {
    // لا شبكة: نبقى على نسختنا
  }
}

// إعادة المحاولة عند عودة الاتصال، وكل 30 ثانية احتياطاً
// أرشيف المحادثات بعد النقاط: لكل أجهزة المدير نسخة واحدة على الخادم
const syncAll = () => flush().then(pullStructure).then(pullPoints)
  .then(() => import('./msg-sync.js')).then((x) => x.syncMessages()).catch(() => {});
if (typeof window !== 'undefined') {
  window.addEventListener('online', syncAll);
  setInterval(syncAll, 30000);
  setTimeout(syncAll, 4000); // عند الفتح: لا ننتظر نصف دقيقة
}
