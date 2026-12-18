// زر رجوع في الشريط العلوي (الإعدادات، المؤسسة): إلى الشاشة السابقة في التطبيق، أو إلى الكرة الرئيسية
// إن فُتحت الشاشة مباشرة. before() اختياري: يعيد true إن عالج الضغطة بنفسه (كإغلاق نافذة مفتوحة).
// يعيد دالة تزيل الزر عند مغادرة الشاشة.
export function addTopbarBack({ before } = {}) {
  const topbar = document.querySelector('.topbar');
  if (!topbar) return () => {};
  topbar.querySelector('.topbar__back')?.remove();
  const back = document.createElement('button');
  back.type = 'button';
  back.className = 'topbar__back';
  back.setAttribute('aria-label', 'رجوع');
  back.innerHTML = '<svg viewBox="0 0 24 24" width="22" height="22" aria-hidden="true"><path d="M9 5l7 7-7 7" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round"/></svg>';
  const cameFrom = sessionStorage.getItem('prevRoute');
  back.addEventListener('click', () => {
    if (before?.()) return;
    if (cameFrom && history.length > 1) history.back();
    else location.hash = '#/chats';
  });
  topbar.prepend(back);
  return () => back.remove();
}
