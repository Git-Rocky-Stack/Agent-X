import assert from 'node:assert/strict';
import { createRequire } from 'node:module';
import { test } from 'node:test';
import { h, open } from './dom.mjs';

const { extractFullPage } = createRequire(import.meta.url)('../test-out/content/extractors.js');

function textOf(...children) {
  open(h('body', null, ...children));
  return extractFullPage().content;
}

test('a line break inside a paragraph separates its lines', () => {
  assert.equal(textOf(h('p', null, '12 High Street', h('br'), 'Leeds')), '12 High Street\nLeeds');
});

test('the blocks of one list item do not run together', () => {
  assert.equal(
    textOf(h('ul', null, h('li', null, h('p', null, 'Oil'), h('p', null, 'Every year')), h('li', null, 'Belt'))),
    '- Oil\n  Every year\n- Belt');
});

test('a list inside a list keeps its own items', () => {
  assert.equal(
    textOf(h('ul', null, h('li', null, 'Fruit', h('ul', null, h('li', null, 'Apple'), h('li', null, 'Pear'))), h('li', null, 'Bread'))),
    '- Fruit\n  - Apple\n  - Pear\n- Bread');
});

test('a sentence with a link in it stays one line', () => {
  assert.equal(
    textOf(h('div', null, 'Read the ', h('a', null, 'manual'), ' first.')),
    'Read the manual first.');
});

test('inline elements that a style sheet sets apart are set apart', () => {
  assert.equal(
    textOf(h('div', { display: 'flex' }, h('span', { display: 'block' }, 'By Jane'), h('span', { display: 'block' }, '5 min read'))),
    'By Jane\n\n5 min read');
  assert.equal(textOf(h('div', null, h('button', null, 'Save'), h('button', null, 'Cancel'))), 'Save Cancel');
});

test('a table row is one line with its cells apart', () => {
  assert.equal(
    textOf(h('table', null,
      h('tr', null, h('th', null, 'City'), h('th', null, 'Rooms')),
      h('tr', null, h('td', null, 'New York'), h('td', null, '3'), h('td', null)))),
    'City | Rooms\n\nNew York | 3');
});

test('code keeps its lines and indentation, whatever its highlighting', () => {
  assert.equal(
    textOf(h('pre', null, h('span', null, 'if'), ' (ok) {\n  ', h('span', null, 'run'), '();\n}\n')),
    '```\nif (ok) {\n  run();\n}\n```');
});

test('a heading is one line above its text', () => {
  assert.equal(
    textOf(h('h2', null, 'Care', h('br'), 'and use'), h('p', null, 'Keep  it\n   dry.')),
    '## Care and use\n\nKeep it dry.');
});

test('scripts, navigation and hidden parts are left out', () => {
  assert.equal(
    textOf(h('nav', null, 'Home'), h('p', null, 'Text', h('script', null, 'track()')), h('div', { hidden: '' }, 'token')),
    'Text');
});
