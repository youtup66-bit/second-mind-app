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
  const list = await pending();
  list.push({ id: uid(), kind, data, at: Date.now() });
  await setSetting(KEY, list.slice(-500));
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
  const list = await pending();
  if (!list.length) return;
  flushing = true;
  try {
    const base = await lanBase();
    const res = await fetch(`${base}/api/sync`, {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: JSON.stringify({ ops: list }),
      cache: 'no-store',
    });
    if (!res.ok) return;
    const { acked = [] } = await res.json();
    const done = new Set(acked);
    await setSetting(KEY, (await pending()).filter((op) => !done.has(op.id)));
    emit();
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

// إعادة المحاولة عند عودة الاتصال، وكل 30 ثانية احتياطاً
if (typeof window !== 'undefined') {
  window.addEventListener('online', () => { flush().then(pullStructure); });
  setInterval(() => { flush().then(pullStructure); }, 30000);
}
