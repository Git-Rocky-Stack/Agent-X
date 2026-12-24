import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { test } from 'node:test';

const require = createRequire(import.meta.url);
const worker = require.resolve('../test-out/background/background.js');

const PAGE = {
  title: 'Page', author: null, publishedDate: null, wordCount: 1, url: 'https://example.com', content: 'Text', clipMode: 'reader',
};

/** Starts the worker in a browser with the given tabs, and an Agent-X that answers clips with a status. */
function start({ tabs = [{ id: 1 }], clipStatus = 200, extract = () => PAGE } = {}) {
  const calls = [];
  const released = [];
  let listener;
  globalThis.chrome = {
    runtime: { id: 'clipper', onMessage: { addListener: (added) => { listener = added; } } },
    storage: {
      local: { get: async () => ({ apiToken: 'token' }), set: async () => {}, remove: async () => {} },
      onChanged: { addListener: () => {} },
    },
    tabs: { query: async () => tabs },
    scripting: {
      executeScript: async ({ target, func }) => {
        calls.push('read');
        return [{ result: func ? await extract(target.tabId) : undefined }];
      },
    },
    permissions: { remove: async (permissions) => { calls.push('release'); released.push(permissions); return true; } },
  };
  globalThis.fetch = async (url) => {
    if (url.endsWith('/api/inbox/clip')) {
      const data = { inboxItemId: 1, status: 'pending', message: '' };
      return new Response(JSON.stringify({ success: true, data }), { status: clipStatus });
    }

    const data = { connected: true, version: '2.2.0', inboxEnabled: true, provider: 'local' };
    return new Response(JSON.stringify({ success: true, data }));
  };

  delete require.cache[worker];
  require(worker);
  const send = (message) => new Promise((resolve) => { listener(message, { id: 'clipper' }, resolve); });
  return { calls, released, send };
}

test('access to all sites is given back once the tabs were read', async () => {
  const { calls, released, send } = start({ tabs: [{ id: 1 }, { id: 2 }] });

  const response = await send({ action: 'clipAllTabs' });

  assert.deepEqual(response.data.map((tab) => tab.status), ['clipped', 'clipped']);
  assert.deepEqual(released, [{ origins: ['http://*/*', 'https://*/*'] }]);
  assert.equal(calls.at(-1), 'release');
});

test('access that a closed popup left behind is given back when the popup opens again', async () => {
  const { calls, send } = start();

  await send({ action: 'checkConnection' });

  assert.deepEqual(calls, ['release']);
});

test('opening the popup does not take the access away from tabs still being read', async () => {
  let release;
  const { calls, send } = start({ extract: () => new Promise((resolve) => { release = () => resolve(PAGE); }) });

  const reading = send({ action: 'clipAllTabs' });
  while (!release) await new Promise(setImmediate);
  await send({ action: 'checkConnection' });
  assert.ok(!calls.includes('release'));

  release();
  await reading;
  assert.equal(calls.at(-1), 'release');
});

test('a tab that was not sent says why', async () => {
  const { send } = start({ clipStatus: 401 });

  const response = await send({ action: 'clipAllTabs' });

  assert.equal(response.data[0].status, 'error');
  assert.match(response.data[0].error, /no longer accepts the token/);
});
