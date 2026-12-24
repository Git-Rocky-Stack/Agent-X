import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { test } from 'node:test';

const { describeTabResults } = createRequire(import.meta.url)('../test-out/tab-results.js');

const tab = (status, error) => ({ title: '', url: '', status, error });

test('all tabs sent', () => {
  assert.deepEqual(
    describeTabResults([tab('clipped'), tab('clipped')]),
    { tone: 'go', text: 'Tabs in the Smart Inbox: 2 of 2.' });
});

test('the reason for a tab that was not sent is said, once for all tabs that share it', () => {
  const reason = 'Agent-X did not answer. Check that it is running.';

  assert.deepEqual(
    describeTabResults([tab('clipped'), tab('skipped', 'No text to clip.'), tab('error', reason), tab('error', reason)]),
    { tone: 'hold', text: `Tabs in the Smart Inbox: 1 of 4. Without text or access: 1. Not sent: 2. ${reason}` });
});

test('no tab sent is a fault', () => {
  assert.equal(describeTabResults([tab('skipped')]).tone, 'fault');
});
