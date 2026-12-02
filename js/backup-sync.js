// نسخ بيانات الجهاز إلى خادم المؤسسة (المرحلة الأولى: نسخ فقط، بلا استعادة).
// لا تُرسل الإعدادات الحساسة (مفتاح Gemini، رموز الجلسات، التلميحات)، ولا صور الكروب.
import { exportData, getSetting } from './storage.js';
import { api } from './cloud.js';
import { DEFAULT_SERVER } from './net-defaults.js';

const clean = (v) => String(v || '').trim().replace(/\/+$/, '');

export async function backupToServer() {
  const { auth } = await api();
  await auth.authStateReady();
  const user = auth.currentUser;
  if (!user) throw new Error('سجّل الدخول إلى حسابك أولاً.');
  const token = await user.getIdToken();
  const base = clean(await getSetting('netServer', '')) || DEFAULT_SERVER;
  if (!/^https?:\/\//.test(base)) throw new Error('اكتب عنوان خادم المؤسسة في الإعدادات ← الشبكة.');

  const d = await exportData({ withGroup: true });
  const payload = {
    format: 1,
    exportedAt: Date.now(),
    account: user.uid,
    entries: d.entries,
    messages: d.messages,
    summaries: d.summaries,
    points: d.points,
    group: (d.group || []).map((m) => (m.image ? { ...m, image: null, imageOmitted: true } : m)),
    tasks: await getSetting(`tasks_${user.uid}`, []),
  };

  let res;
  try {
    res = await fetch(`${base}/api/backup`, {
      method: 'POST',
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: JSON.stringify(payload),
      cache: 'no-store',
    });
  } catch {
    throw new Error('تعذّر الوصول إلى خادم المؤسسة. تأكد أنك على الشبكة الداخلية.');
  }
  const data = await res.json().catch(() => ({}));
  if (res.status === 401) throw new Error('الخادم رفض هوية الحساب. سجّل الدخول من جديد.');
  if (!res.ok || !data.ok) throw new Error('تعذّر حفظ النسخة على الخادم.');
  return data.at;
}
