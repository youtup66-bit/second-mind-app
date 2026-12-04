import assert from 'node:assert/strict';
import { test } from 'node:test';
import { secureHttpsOrigin } from './net-defaults.js';

test('normalizes HTTPS host and current-IP origins', () => {
  assert.equal(secureHttpsOrigin('https://10.112.254.234:8443/'), 'https://10.112.254.234:8443');
  assert.equal(secureHttpsOrigin('https://aqli-server.internal:8443'), 'https://aqli-server.internal:8443');
  assert.equal(secureHttpsOrigin(''), '');
});

test('rejects insecure or ambiguous server URLs', () => {
  for (const value of [
    'http://10.112.254.234:8443',
    'https://aqli-server.internal:8443/api',
    'https://user:password@aqli-server.internal:8443',
    'not a URL',
  ]) {
    assert.throws(() => secureHttpsOrigin(value));
  }
});
