// إعداد ESLint عام لأي مشروع JavaScript (بلا خطوة بناء أو معها).
// يحمّل الحزم من LINT_HOME (افتراضياً C:\Users\ah\tools\lint) لأن المشروع نفسه قد لا يملك node_modules.
import { createRequire } from 'node:module';
import path from 'node:path';
import os from 'node:os';
import { pathToFileURL } from 'node:url';

const home = process.env.LINT_HOME || path.join(os.homedir(), 'tools', 'lint');
const req = createRequire(path.join(home, 'package.json'));
const load = async (name) => (await import(pathToFileURL(req.resolve(name)).href)).default;
const js = await load('@eslint/js');
const globals = await load('globals');

const shared = {
  ...globals.browser,
  ...globals.serviceworker,
  ...globals.node,
  ...globals.es2024,
};

const rules = {
  ...js.configs.recommended.rules,
  'no-unused-vars': ['warn', { args: 'none', caughtErrors: 'none', varsIgnorePattern: '^_', ignoreRestSiblings: true }],
  'no-empty': ['warn', { allowEmptyCatch: true }],
  'no-useless-escape': 'off',
  'no-prototype-builtins': 'off',
  'no-control-regex': 'off',
  'no-misleading-character-class': 'off', // نصوص عربية مع تشكيل
  'no-irregular-whitespace': ['error', { skipStrings: true, skipComments: true, skipRegExps: true, skipTemplates: true }],
  'no-cond-assign': ['warn', 'except-parens'],
  'no-constant-condition': ['warn', { checkLoops: false }],
  'no-async-promise-executor': 'warn',
};

export default [
  {
    ignores: [
      '**/node_modules/**', '**/dist/**', '**/build/**', '**/vendor/**', '**/*.min.js',
      '**/.git/**', '**/coverage/**', '**/llama-src/**', '**/android/**/assets/**',
    ],
  },
  {
    files: ['**/*.js', '**/*.mjs'],
    languageOptions: { ecmaVersion: 'latest', sourceType: 'module', globals: shared },
    rules,
  },
  {
    files: ['**/*.cjs'],
    languageOptions: { ecmaVersion: 'latest', sourceType: 'commonjs', globals: shared },
    rules,
  },
];
