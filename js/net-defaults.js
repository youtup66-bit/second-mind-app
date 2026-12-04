// العنوان الافتراضي لخادم المؤسسة الداخلي. يأتي مع التطبيق، ويستطيع المستخدم تغييره من الإعدادات ← الشبكة.
// عند بناء ملف APK لمؤسسة أخرى يُغيَّر هذا السطر فقط.
export const DEFAULT_SERVER = 'https://aqli-server.internal:8443';

export function secureHttpsOrigin(value) {
  const text = String(value || '').trim().replace(/\/+$/, '');
  if (!text) return '';

  let url;
  try { url = new URL(text); }
  catch { throw new Error('أدخل عنواناً صالحاً مثل https://10.0.0.20:8443.'); }

  if (url.protocol !== 'https:' || !url.hostname || url.username || url.password ||
      url.search || url.hash || (url.pathname && url.pathname !== '/')) {
    throw new Error('استخدم عنوان HTTPS فقط، بلا مسار إضافي أو بيانات دخول داخل الرابط.');
  }
  return url.origin;
}
