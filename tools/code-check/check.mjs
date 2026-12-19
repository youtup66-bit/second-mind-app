#!/usr/bin/env node
// فحص كود عام لأي مشروع: صياغة JS/JSON، الاستيرادات النسبية والأسماء المستوردة،
// مراجع HTML المحلية، قائمة التخزين المسبق في sw.js، أسرار مكشوفة، ESLint، واختبارات (اختيارية).
//
// الاستعمال:  node check.mjs [مجلد المشروع] [--tests] [--no-eslint] [--all-files]
//   --tests      يشغّل اختبارات المشروع (npm test أو node --test) — فقط عند طلب المستخدم
//   --no-eslint  يتخطى ESLint
//   --all-files  يشمل الملفات غير المتتبعة في git (الافتراضي: المتتبعة فقط)
// رمز الخروج 1 إن وُجدت أخطاء (لا تحذيرات).

import { spawnSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';

const args = process.argv.slice(2);
const flag = (f) => args.includes(f);
const root = path.resolve(args.find((a) => !a.startsWith('--')) || '.');
const here = path.dirname(fileURLToPath(import.meta.url));
const LINT_HOME = process.env.LINT_HOME || path.join(os.homedir(), 'tools', 'lint');

const SKIP_DIR = /(^|\/)(node_modules|dist|build|vendor|coverage|\.git|\.gradle|\.idea|llama-src|\.cxx)(\/|$)/;
const SKIP_FILE = /\.min\.js$|(^|\/)android\/.*\/assets\//;

const errors = [];
const warnings = [];
const err = (file, msg) => errors.push(`${file}: ${msg}`);
const warn = (file, msg) => warnings.push(`${file}: ${msg}`);

// ---------- قائمة الملفات ----------
function listFiles() {
  const git = spawnSync('git', ['ls-files', ...(flag('--all-files') ? ['-co', '--exclude-standard'] : [])], { cwd: root, encoding: 'utf8', maxBuffer: 64 << 20 });
  let files;
  if (git.status === 0 && git.stdout.trim()) {
    files = git.stdout.split('\n').filter(Boolean);
  } else {
    files = [];
    const walk = (dir) => {
      for (const e of fs.readdirSync(path.join(root, dir), { withFileTypes: true })) {
        const rel = dir ? `${dir}/${e.name}` : e.name;
        if (SKIP_DIR.test(rel)) continue;
        if (e.isDirectory()) walk(rel); else files.push(rel);
      }
    };
    walk('');
  }
  return files.filter((f) => !SKIP_DIR.test(f) && !SKIP_FILE.test(f) && fs.existsSync(path.join(root, f)));
}

const files = listFiles();
const has = new Set(files);
const read = (rel) => fs.readFileSync(path.join(root, rel), 'utf8');
const exists = (rel) => has.has(rel) || fs.existsSync(path.join(root, rel));
const jsFiles = files.filter((f) => /\.(m|c)?js$/.test(f));

// ---------- 1) الصياغة ----------
for (const f of jsFiles) {
  const r = spawnSync(process.execPath, ['--check', path.join(root, f)], { encoding: 'utf8' });
  if (r.status !== 0) {
    const line = (r.stderr || '').split('\n').find((l) => /Error/.test(l)) || 'syntax error';
    err(f, `صياغة: ${line.trim()}`);
  }
}
for (const f of files.filter((x) => x.endsWith('.json') || x.endsWith('.webmanifest'))) {
  if (/(^|\/)(tsconfig|jsconfig)[^/]*\.json$|(^|\/)\.vscode\//.test(f)) continue; // تسمح بالتعليقات
  try { JSON.parse(read(f).replace(/^﻿/, '')); } catch (e) { err(f, `JSON غير صالح: ${e.message}`); }
}

// ---------- 2) الاستيرادات النسبية والأسماء ----------
const exportCache = new Map();
function exportsOf(rel) {
  if (exportCache.has(rel)) return exportCache.get(rel);
  const src = read(rel);
  let names = new Set();
  if (/export\s*\*\s*from/.test(src)) names = null; // لا نستطيع الحكم
  else {
    for (const m of src.matchAll(/export\s+(?:default\s+)?(?:async\s+)?(?:function\*?|class|const|let|var)\s+([A-Za-z_$][\w$]*)/g)) names.add(m[1]);
    for (const m of src.matchAll(/export\s+(?:const|let|var)\s*\{([^}]*)\}/g)) for (const p of m[1].split(',')) { const n = p.split(':').pop().trim().split('=')[0].trim(); if (n) names.add(n); }
    for (const m of src.matchAll(/export\s*\{([^}]*)\}/g)) for (const p of m[1].split(',')) { const n = p.trim().split(/\s+as\s+/).pop().trim(); if (n) names.add(n); }
    if (/export\s+default/.test(src)) names.add('default');
  }
  exportCache.set(rel, names);
  return names;
}
const stripComments = (s) => s.replace(/\/\*[\s\S]*?\*\//g, '').replace(/(^|[^:\\'"`])\/\/.*$/gm, '$1');
for (const f of jsFiles.filter((x) => !x.endsWith('.cjs'))) {
  const src = stripComments(read(f));
  const dir = path.posix.dirname(f);
  const specs = [];
  for (const m of src.matchAll(/import\s+([\w$\s{},*]+?)\s+from\s*['"](\.{1,2}\/[^'"]+)['"]/g)) specs.push({ what: m[1], spec: m[2] });
  for (const m of src.matchAll(/export\s+(?:\*|\{[^}]*\})\s+from\s*['"](\.{1,2}\/[^'"]+)['"]/g)) specs.push({ spec: m[1] });
  for (const m of src.matchAll(/import\s*\(\s*['"](\.{1,2}\/[^'"]+)['"]\s*\)/g)) specs.push({ spec: m[1] });
  for (const m of src.matchAll(/import\s*['"](\.{1,2}\/[^'"]+)['"]/g)) specs.push({ spec: m[1] });
  for (const { what, spec } of specs) {
    const target = path.posix.normalize(path.posix.join(dir, spec.split(/[?#]/)[0]));
    if (!exists(target)) { err(f, `استيراد ملف غير موجود: ${spec}`); continue; }
    if (!what || !/\.(m)?js$/.test(target)) continue;
    const named = /\{([^}]*)\}/.exec(what);
    if (!named) continue;
    const ex = exportsOf(target);
    if (!ex) continue;
    for (const part of named[1].split(',')) {
      const name = part.trim().split(/\s+as\s+/)[0].trim();
      if (name && !ex.has(name)) err(f, `"${name}" غير مُصدَّر من ${spec}`);
    }
  }
}

// ---------- 3) مراجع HTML المحلية ----------
for (const f of files.filter((x) => x.endsWith('.html'))) {
  const src = read(f).replace(/<!--[\s\S]*?-->/g, '');
  const dir = path.posix.dirname(f);
  for (const m of src.matchAll(/<(?:script|img|link|source|audio|video|iframe)\b[^>]*?\s(?:src|href)\s*=\s*["']([^"'#?]+)/gi)) {
    const ref = m[1].trim();
    if (!ref || /^(https?:|data:|blob:|mailto:|tel:|javascript:|\/\/|\$\{|\{\{)/i.test(ref) || ref === '/' || ref === './') continue;
    const target = ref.startsWith('/') ? ref.slice(1) : path.posix.normalize(path.posix.join(dir, ref));
    if (!exists(target)) warn(f, `مرجع محلي غير موجود: ${ref}`);
  }
}

// ---------- 4) قائمة التخزين المسبق في Service Worker ----------
for (const f of files.filter((x) => /(^|\/)(sw|service-worker)\.js$/.test(x))) {
  const src = stripComments(read(f));
  const dir = path.posix.dirname(f);
  for (const arr of src.matchAll(/\[((?:\s*['"][^'"]+['"]\s*,?)+)\s*\]/g)) {
    const items = [...arr[1].matchAll(/['"]([^'"]+)['"]/g)].map((m) => m[1]);
    if (items.filter((i) => /\.(js|css|html|png|svg|json|webmanifest|ico|woff2?|ttf|jpg|webp|mp3|wav)(\?.*)?$/.test(i)).length < 2) continue;
    for (const raw of items) {
      const item = raw.split(/[?#]/)[0];
      if (!item || item === '/' || item === './' || /^(https?:)?\/\//.test(item)) continue;
      const target = item.startsWith('/') ? item.slice(1) : path.posix.normalize(path.posix.join(dir, item));
      if (!exists(target)) err(f, `ملف في قائمة التخزين المسبق غير موجود: ${raw}`);
    }
  }
}

// ---------- 5) أسرار مكشوفة ----------
const SECRET = [
  [/-----BEGIN (?:RSA |EC |OPENSSH |DSA |ENCRYPTED )?PRIVATE KEY-----/, 'مفتاح خاص', true],
  [/\bghp_[A-Za-z0-9]{36}\b|\bgithub_pat_[A-Za-z0-9_]{40,}/, 'رمز GitHub', true],
  [/\bsk-ant-[A-Za-z0-9_-]{20,}/, 'مفتاح Anthropic', true],
  [/\bsk-(?:proj-)?[A-Za-z0-9]{32,}\b/, 'مفتاح OpenAI', true],
  [/\bAKIA[0-9A-Z]{16}\b/, 'مفتاح AWS', true],
  [/\bxox[abprs]-[A-Za-z0-9-]{10,}/, 'رمز Slack', true],
  [/"private_key"\s*:\s*"-----BEGIN/, 'حساب خدمة Google', true],
  [/\bAIza[0-9A-Za-z_-]{35}\b/, 'مفتاح Google/Firebase (مفاتيح Firebase للويب عامة عادة، تأكد أنه ليس مفتاح Gemini)', false],
];
for (const f of files) {
  if (/(^|\/)(\.env(\..*)?|.*\.(pfx|p12|jks|keystore|pem|key))$/i.test(f) && !/\.example$|\.sample$/.test(f)) {
    err(f, 'ملف أسرار/شهادة متتبَّع في git');
    continue;
  }
  if (!/\.(m|c)?js$|\.(ts|json|html|ya?ml|kts?|gradle|properties|env|txt|md|ps1|sh|cs|config|xml)$/i.test(f)) continue;
  let src;
  try { src = read(f); } catch { continue; }
  if (src.length > 2_000_000) continue;
  for (const [re, label, hard] of SECRET) if (re.test(src)) (hard ? err : warn)(f, `سر محتمل: ${label}`);
}

// ---------- 6) ESLint ----------
let eslintNote = '';
if (!flag('--no-eslint') && jsFiles.length) {
  const bin = path.join(LINT_HOME, 'node_modules', 'eslint', 'bin', 'eslint.js');
  if (!fs.existsSync(bin)) eslintNote = `ESLint غير مثبت في ${LINT_HOME} (npm i -D eslint@9 globals@15 هناك) — تُخطّي`;
  else {
    // دفعات صغيرة كي لا يتجاوز سطر الأوامر حد ويندوز
    const report = [];
    for (let i = 0; i < jsFiles.length && !eslintNote; i += 80) {
      const r = spawnSync(process.execPath, [bin, '--config', path.join(here, 'eslint.config.mjs'), '--format', 'json', '--no-warn-ignored', ...jsFiles.slice(i, i + 80)], { cwd: root, encoding: 'utf8', maxBuffer: 256 << 20, env: { ...process.env, LINT_HOME } });
      try { report.push(...JSON.parse(r.stdout)); } catch { eslintNote = `فشل تشغيل ESLint: ${(r.stderr || r.stdout).slice(0, 400)}`; }
    }
    if (report.length) {
      for (const file of report) {
        const rel = path.relative(root, file.filePath).replace(/\\/g, '/');
        for (const m of file.messages) (m.severity === 2 ? err : warn)(rel, `${m.line}:${m.column} ${m.message} (${m.ruleId || 'parse'})`);
      }
    }
  }
}

// ---------- 7) الاختبارات (عند الطلب فقط) ----------
let testNote = 'الاختبارات لم تُشغَّل (أضف --tests عند طلب المستخدم)';
if (flag('--tests')) {
  let pkg = null;
  try { pkg = JSON.parse(read('package.json')); } catch {}
  const testFiles = files.filter((f) => /\.test\.(m|c)?js$|(^|\/)test\/.*\.(m|c)?js$/.test(f));
  let r;
  if (pkg?.scripts?.test && !/no test specified/.test(pkg.scripts.test)) r = spawnSync('npm', ['test', '--silent'], { cwd: root, encoding: 'utf8', shell: true, maxBuffer: 64 << 20 });
  else if (testFiles.length) r = spawnSync(process.execPath, ['--test', ...testFiles], { cwd: root, encoding: 'utf8', maxBuffer: 64 << 20 });
  if (!r) testNote = 'لا توجد اختبارات';
  else {
    testNote = r.status === 0 ? 'الاختبارات نجحت' : 'الاختبارات فشلت';
    if (r.status !== 0) err('tests', ((r.stdout || '') + (r.stderr || '')).split('\n').filter((l) => /fail|error|not ok|✖/i.test(l)).slice(0, 15).join('\n    ') || 'فشل');
  }
}

// ---------- التقرير ----------
const cap = (list, n) => list.slice(0, n).map((l) => `  - ${l}`).join('\n') + (list.length > n ? `\n  … و${list.length - n} أخرى` : '');
console.log(`فحص: ${root}`);
console.log(`ملفات: ${files.length} (JS: ${jsFiles.length})`);
if (eslintNote) console.log(eslintNote);
console.log(testNote);
console.log(`\nأخطاء: ${errors.length}`);
if (errors.length) console.log(cap(errors, 80));
console.log(`\nتحذيرات: ${warnings.length}`);
if (warnings.length) console.log(cap(warnings, 60));
process.exit(errors.length ? 1 : 0);
