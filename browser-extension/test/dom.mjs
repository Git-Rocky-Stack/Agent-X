/**
 * The few parts of a page the extractors read: nested elements with text, and how each is displayed.
 * Enough to test them in Node, without a browser or a package that imitates one.
 */

const DISPLAY = {
  article: 'block', body: 'block', div: 'block', h1: 'block', h2: 'block', main: 'block', nav: 'block', p: 'block',
  pre: 'block', section: 'block', table: 'table', tr: 'table-row', td: 'table-cell', th: 'table-cell',
  ul: 'block', li: 'list-item', button: 'inline-block',
};

/** An element. Its attributes may hold a display, for what a style sheet makes of it. */
export function h(tag, attributes, ...children) {
  return {
    nodeType: 1,
    tagName: tag.toUpperCase(),
    display: attributes?.display ?? DISPLAY[tag] ?? 'inline',
    style: {},
    hasAttribute: (name) => name in (attributes ?? {}),
    childNodes: children.map((child) => (typeof child === 'string' ? { nodeType: 3, textContent: child, childNodes: [] } : child)),
  };
}

/** Makes an element the body of the page that the extractors see. */
export function open(body) {
  globalThis.Node = { ELEMENT_NODE: 1, TEXT_NODE: 3 };
  globalThis.getComputedStyle = (element) => ({ display: element.display });
  globalThis.location = { href: 'https://example.com/page' };
  globalThis.document = { title: 'Page', body, querySelector: () => null };
}
