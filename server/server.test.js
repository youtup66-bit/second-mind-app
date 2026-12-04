const assert = require('node:assert/strict');
const { spawn, spawnSync } = require('node:child_process');
const fs = require('node:fs');
const net = require('node:net');
const os = require('node:os');
const path = require('node:path');
const { after, test } = require('node:test');

const root = path.resolve(__dirname, '..');
const serverFile = path.join(__dirname, 'server.js');
const dataDir = fs.mkdtempSync(path.join(os.tmpdir(), 'aqli-admin-test-'));
const password = 'test-admin-password';
const env = {
  ...process.env,
  AQLI_DATA: dataDir,
  AQLI_DNS_NAME: 'aqli-test.internal',
  AQLI_ADAPTER_MAC: '00:11:22:33:44:55',
};
let child;
let baseUrl;
let adminToken;

function freePort() {
  return new Promise((resolve, reject) => {
    const server = net.createServer();
    server.once('error', reject);
    server.listen(0, '127.0.0.1', () => {
      const { port } = server.address();
      server.close((error) => error ? reject(error) : resolve(port));
    });
  });
}

async function request(pathname, { method = 'GET', body, token = adminToken } = {}) {
  const response = await fetch(`${baseUrl}${pathname}`, {
    method,
    headers: {
      ...(body ? { 'Content-Type': 'application/json' } : {}),
      ...(token ? { Authorization: `Bearer ${token}` } : {}),
    },
    body: body ? JSON.stringify(body) : undefined,
  });
  return { status: response.status, data: await response.json() };
}

async function uploadApk({ channel = 'dev', releaseName = '1.2-test', notes = 'LAN update', bytes, token = adminToken }) {
  const response = await fetch(`${baseUrl}/admin/api/app-updates`, {
    method: 'POST',
    headers: {
      Authorization: `Bearer ${token}`,
      'Content-Type': 'application/vnd.android.package-archive',
      'X-Aqli-Channel': channel,
      'X-Aqli-Release': Buffer.from(releaseName).toString('base64'),
      'X-Aqli-Notes': Buffer.from(notes).toString('base64'),
    },
    body: bytes,
  });
  return { status: response.status, data: await response.json() };
}

async function startServer() {
  const port = await freePort();
  baseUrl = `http://127.0.0.1:${port}`;
  const configured = spawnSync(process.execPath, [serverFile, 'setadmin-stdin'], {
    cwd: root,
    env: { ...env, PORT: String(port), HOST: '127.0.0.1' },
    input: `${password}\n`,
    encoding: 'utf8',
  });
  assert.equal(configured.status, 0, configured.stderr || configured.stdout);

  const duplicateAdmin = spawnSync(process.execPath, [serverFile, 'setadmin-stdin'], {
    cwd: root,
    env: { ...env, PORT: String(port), HOST: '127.0.0.1' },
    input: 'another-admin-password\n',
    encoding: 'utf8',
  });
  assert.notEqual(duplicateAdmin.status, 0);
  assert.match(duplicateAdmin.stderr, /مضبوطة مسبقاً/);

  child = spawn(process.execPath, [serverFile], {
    cwd: root,
    env: { ...env, PORT: String(port), HOST: '127.0.0.1' },
    stdio: 'ignore',
  });

  const deadline = Date.now() + 10000;
  while (Date.now() < deadline) {
    if (child.exitCode !== null) throw new Error(`Test server exited with code ${child.exitCode}`);
    try {
      const response = await fetch(`${baseUrl}/health`);
      if (response.ok) return;
    } catch { /* Wait for the listener to start. */ }
    await new Promise((resolve) => setTimeout(resolve, 100));
  }
  throw new Error('Test server did not start in time');
}

after(() => {
  if (child && child.exitCode === null) child.kill();
  fs.rmSync(dataDir, { recursive: true, force: true });
});

test('admin structure API authenticates, validates, saves, and detects stale edits', async () => {
  await startServer();

  const unauthorized = await request('/admin/api/structure', { token: '' });
  assert.equal(unauthorized.status, 401);

  const login = await request('/admin/api/login', {
    method: 'POST',
    token: '',
    body: { password },
  });
  assert.equal(login.status, 200);
  adminToken = login.data.token;

  const apkBytes = Buffer.from([0x50, 0x4b, 0x03, 0x04, 0x01, 0x02, 0x03, 0x04]);
  const unauthorizedUpload = await uploadApk({ bytes: apkBytes, token: '' });
  assert.equal(unauthorizedUpload.status, 401);

  const invalidChannel = await uploadApk({ channel: 'other', bytes: apkBytes });
  assert.equal(invalidChannel.status, 400);

  const invalidApk = await uploadApk({ bytes: Buffer.from('not an apk') });
  assert.equal(invalidApk.status, 400);

  const apkUpload = await uploadApk({ bytes: apkBytes });
  assert.equal(apkUpload.status, 201);
  assert.equal(apkUpload.data.release.channel, 'dev');
  assert.equal(apkUpload.data.release.releaseName, '1.2-test');
  assert.equal(apkUpload.data.release.sha256, require('node:crypto').createHash('sha256').update(apkBytes).digest('hex'));

  const apkManifest = await fetch(`${baseUrl}/api/app-updates/dev/latest`);
  assert.equal(apkManifest.status, 200);
  const apkMetadata = await apkManifest.json();
  assert.equal(apkMetadata.releaseName, '1.2-test');
  assert.equal(apkMetadata.notes, 'LAN update');
  const apkDownload = await fetch(`${baseUrl}${apkMetadata.downloadUrl}`);
  assert.equal(apkDownload.status, 200);
  assert.equal(apkDownload.headers.get('content-type'), 'application/vnd.android.package-archive');
  assert.deepEqual(Buffer.from(await apkDownload.arrayBuffer()), apkBytes);

  const apkHistory = await request('/admin/api/app-updates');
  assert.equal(apkHistory.status, 200);
  assert.equal(apkHistory.data.releases.dev.length, 1);
  assert.equal(apkHistory.data.releases.main.length, 0);

  const status = await request('/admin/api/status');
  assert.equal(status.status, 200);
  assert.equal(status.data.protocol, 'http');
  assert.equal(status.data.httpsOnly, false);
  assert.equal(status.data.httpsPort, null);
  assert.equal(status.data.dnsName, 'aqli-test.internal');
  assert.equal(status.data.adapterMac, '00:11:22:33:44:55');

  const empty = await request('/admin/api/structure');
  assert.equal(empty.status, 200);
  assert.equal(empty.data.structure, null);

  const structure = {
    nodes: [
      { id: 'root', type: 'dept', name: 'المؤسسة', parent: null },
      { id: 'division1', type: 'division', name: 'شعبة الصيانة', parent: 'root' },
    ],
    people: {},
  };
  const saved = await request('/admin/api/structure', {
    method: 'PUT',
    body: { expectedSavedAt: 0, structure },
  });
  assert.equal(saved.status, 200);
  assert.ok(saved.data.savedAt > 0);

  const loaded = await request('/admin/api/structure');
  assert.equal(loaded.data.structure.nodes.length, 2);
  assert.equal(loaded.data.structure.savedBy, 'windows-admin');

  const stale = await request('/admin/api/structure', {
    method: 'PUT',
    body: { expectedSavedAt: 0, structure },
  });
  assert.equal(stale.status, 409);

  const invalid = await request('/admin/api/structure', {
    method: 'PUT',
    body: {
      expectedSavedAt: saved.data.savedAt,
      structure: {
        nodes: [
          { id: 'root', type: 'dept', name: 'المؤسسة', parent: null },
          { id: 'branch', type: 'division', name: 'فرع', parent: 'missing' },
        ],
        people: {},
      },
    },
  });
  assert.equal(invalid.status, 400);

  const cyclic = await request('/admin/api/structure', {
    method: 'PUT',
    body: {
      expectedSavedAt: saved.data.savedAt,
      structure: {
        nodes: [
          { id: 'root', type: 'dept', name: 'المؤسسة', parent: null },
          { id: 'branch', type: 'division', name: 'فرع', parent: 'branch' },
        ],
        people: {},
      },
    },
  });
  assert.equal(cyclic.status, 400);
});

test('HTTPS-only mode refuses to start without a TLS certificate', () => {
  const result = spawnSync(process.execPath, [serverFile], {
    cwd: root,
    env: { ...env, PORT: '0', HOST: '0.0.0.0', AQLI_HTTPS_ONLY: '1', AQLI_PFX: '' },
    encoding: 'utf8',
  });
  assert.notEqual(result.status, 0);
  assert.match(result.stderr, /AQLI_HTTPS_ONLY.*AQLI_PFX/);
});
