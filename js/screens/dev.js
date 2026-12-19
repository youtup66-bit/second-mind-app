// نظرة المطوّر (A113): للقراءة فقط، ويرى ما يسمح به المدير من «ما يراه المطوّر».
// كل البيانات من خادم المؤسسة، والخادم نفسه يرفض أي بند لم يسمح به المدير (لا يكفي إخفاؤه هنا).
// المحادثات الخاصة (الثنائية) لا تظهر هنا أبداً.
import { lanDevPerms, lanStructure, lanMembers, lanPoints } from '../lan.js';
import { TYPES } from '../org-structure.js';

export const title = 'نظرة المطوّر';

const ITEMS = {
  structure: 'الهيكل والكرات',
  members: 'المنتسبون',
  rooms: 'قائمة المجموعات',
  roomContent: 'محتوى المجموعات',
  points: 'النقاط والتقييم',
  reports: 'التقارير',
  tasks: 'المهام',
};
const ROLE_LABEL = { manager: 'مدير', head: 'مسؤول', assistant: 'معاون', member: 'منتسب', developer: 'مطوّر' };
const esc = (t) => String(t ?? '').replace(/[&<>"]/g, (c) => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;' }[c]));

let alive = false;

export async function mount(root) {
  alive = true;
  root.innerHTML = '<section class="card dev-view"><p class="muted">أقرأ من خادم المؤسسة…</p></section>';
  await render(root);
}

export function unmount() { alive = false; }

async function render(root) {
  let perms;
  try { perms = await lanDevPerms(); } catch (e) {
    if (!alive) return;
    root.innerHTML = `<section class="card dev-view"><h2>نظرة المطوّر</h2><p class="status status--err">${esc(e.message)}</p>
      <p class="muted">تحتاج الاتصال بشبكة المؤسسة (الإعدادات ← الشبكة).</p><button class="btn" id="dev-retry" type="button">إعادة المحاولة</button></section>`;
    root.querySelector('#dev-retry').addEventListener('click', () => render(root));
    return;
  }
  const can = (k) => perms.mode === 'full' || !!perms.items?.[k];
  // نطلب فقط ما سمح به المدير
  const [st, members, pts] = await Promise.all([
    can('structure') || can('rooms') ? lanStructure().catch(() => null) : null,
    can('members') || can('structure') ? lanMembers().catch(() => []) : [],
    can('points') ? lanPoints().catch(() => null) : null,
  ]);
  if (!alive) return;

  const byUid = new Map(members.filter((m) => m.uid).map((m) => [m.uid, m]));
  const nameOf = (uid) => byUid.get(uid)?.name || 'منتسب';
  const nodes = st?.nodes || [];
  const people = st?.people || {};
  const nodeName = (id) => nodes.find((n) => n.id === id)?.name || '';

  const allowed = Object.entries(ITEMS).map(([k, label]) => `<span class="dev-chip ${can(k) ? 'is-on' : ''}">${can(k) ? '✓' : '✗'} ${label}</span>`).join('');
  const parts = [`<section class="card dev-view">
    <h2>حساب المطوّر</h2>
    <p class="muted">للقراءة فقط. ترى ما سمح به المدير (${perms.mode === 'full' ? 'صلاحيات كاملة' : 'مخصص'})، ولا تستطيع تعديل شيء.</p>
    <div class="dev-chips">${allowed}</div>
    <p class="muted dev-note">🔒 المحادثات الخاصة بين شخصين لا تظهر للمطوّر أبداً.</p>
    <button class="btn btn--ghost" id="dev-refresh" type="button">⟳ تحديث</button>
  </section>`];

  // الهيكل: شجرة الكرات ومن فيها
  if (can('structure')) {
    const kids = (id) => nodes.filter((n) => n.parent === id);
    const inNode = (id) => Object.entries(people).filter(([, p]) => (p.places || []).some((q) => q.node === id));
    const tree = (n) => {
      const who = inNode(n.id).map(([uid, p]) => `<li class="dev-person">${esc(nameOf(uid))}${(p.places || []).some((q) => q.node === n.id && q.assistant) ? ' <small>(معاون)</small>' : ''}</li>`).join('');
      const sub = kids(n.id).map(tree).join('');
      return `<li><span class="dev-node" style="--c:${TYPES[n.type]?.color || '#94a3b8'}">${esc(n.name)}</span> <small class="muted">${esc(TYPES[n.type]?.label || '')}</small>${who || sub ? `<ul>${who}${sub}</ul>` : ''}</li>`;
    };
    const roots = nodes.filter((n) => !n.parent || !nodes.some((x) => x.id === n.parent));
    parts.push(`<section class="card dev-view"><h2>الهيكل</h2>${nodes.length ? `<ul class="dev-tree">${roots.map(tree).join('')}</ul>` : '<p class="muted">لا هيكل على الخادم بعد.</p>'}</section>`);
  }

  // المنتسبون
  if (can('members')) {
    const rows = members.map((m) => `<li><b>${esc(m.name)}</b> <small class="muted">${esc(ROLE_LABEL[m.role] || m.role)}${m.node ? ` · ${esc(nodeName(m.node) || m.node)}` : ''}</small></li>`).join('');
    parts.push(`<section class="card dev-view"><h2>المنتسبون (${members.length})</h2>${rows ? `<ul class="dev-list">${rows}</ul>` : '<p class="muted">لا حسابات مفعّلة بعد.</p>'}</section>`);
  }

  // المجموعات: كرات الهيكل (أسماء وعدد الأعضاء فقط)
  if (can('rooms')) {
    const sub = (id) => { const ids = new Set([id]); let grew = true; while (grew) { grew = false; for (const n of nodes) if (!ids.has(n.id) && ids.has(n.parent)) { ids.add(n.id); grew = true; } } return ids; };
    const count = (n) => { const ids = n.type === 'custom' ? new Set([n.id]) : sub(n.id); return Object.values(people).filter((p) => (p.places || []).some((q) => ids.has(q.node))).length; };
    const rooms = nodes.filter((n) => n.type !== 'employee');
    const contentNote = can('roomContent')
      ? 'محتوى المجموعات ليس محفوظاً على خادم المؤسسة بعد، فلا يظهر هنا.'
      : 'محتوى المجموعات غير متاح للمطوّر.';
    const rows = rooms.map((n) => `<li><button type="button" class="dev-room" data-room="${esc(n.id)}">💬 ${esc(n.type === 'dept' ? 'مجموعة المؤسسة' : n.name)} <small class="muted">${count(n)} عضو</small></button></li>`).join('');
    parts.push(`<section class="card dev-view"><h2>المجموعات (${rooms.length})</h2>${rows ? `<ul class="dev-list">${rows}</ul>` : '<p class="muted">لا مجموعات بعد.</p>'}
      <p class="muted dev-room-msg" id="dev-room-msg" hidden>${esc(contentNote)}</p></section>`);
  }

  // النقاط: المجموع المعتمد لكل منتسب (بلا اقتباسات الرسائل)
  if (can('points')) {
    const totals = new Map();
    for (const p of pts?.records || []) if (p.status === 'approved') totals.set(p.user, (totals.get(p.user) || 0) + (Number(p.points) || 0));
    const rows = [...totals.entries()].sort((a, b) => b[1] - a[1]).map(([u, n]) => `<li><b>${esc(nameOf(u))}</b> <small class="muted">${n} نقطة</small></li>`).join('');
    parts.push(`<section class="card dev-view"><h2>النقاط</h2>${rows ? `<ul class="dev-list">${rows}</ul>` : '<p class="muted">لا نقاط معتمدة بعد.</p>'}</section>`);
  }

  const later = ['reports', 'tasks'].filter(can).map((k) => ITEMS[k]);
  if (later.length) parts.push(`<section class="card dev-view"><p class="muted">${later.join(' و')}: محفوظة على هاتف المدير وليست على خادم المؤسسة بعد.</p></section>`);

  root.innerHTML = parts.join('');
  root.querySelector('#dev-refresh').addEventListener('click', () => render(root));
  root.querySelectorAll('.dev-room').forEach((b) => b.addEventListener('click', () => {
    const msg = root.querySelector('#dev-room-msg');
    if (msg) msg.hidden = false;
  }));
}
