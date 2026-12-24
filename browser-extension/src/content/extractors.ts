/**
 * Page Content Extractors
 *
 * Three extraction modes for the Agent-X Web Clipper.
 * All content extraction reads text nodes only (never innerHTML or outerHTML) for security.
 */

export interface ExtractedPage {
  title: string;
  author: string | null;
  publishedDate: string | null;
  wordCount: number;
  url: string;
  content: string;
  clipMode: 'full' | 'selection' | 'reader';
}

// -- Metadata helpers --------------------------------------------------------

function getMetaContent(name: string): string | null {
  // Try <meta name="..."> first, then <meta property="..."> (Open Graph)
  const byName = document.querySelector<HTMLMetaElement>(`meta[name="${name}"]`);
  if (byName?.content) return byName.content;

  const byProperty = document.querySelector<HTMLMetaElement>(`meta[property="${name}"]`);
  if (byProperty?.content) return byProperty.content;

  return null;
}

function extractTitle(): string {
  return document.title || getMetaContent('og:title') || getMetaContent('twitter:title') || 'Untitled';
}

function extractAuthor(): string | null {
  return getMetaContent('author') ?? getMetaContent('article:author') ?? null;
}

function extractPublishedDate(): string | null {
  const date = getMetaContent('article:published_time')
    ?? getMetaContent('date')
    ?? getMetaContent('pubdate')
    ?? getMetaContent('datePublished');

  if (date) return normalizePublishedDate(date);

  // Try <time> element
  const timeEl = document.querySelector('time[datetime]');
  if (timeEl) {
    const datetime = timeEl.getAttribute('datetime');
    if (datetime) return normalizePublishedDate(datetime);
  }

  return null;
}

function toIsoDate(year: number, month: number, day: number): string | null {
  const date = new Date(Date.UTC(year, month - 1, day));
  if (date.getUTCFullYear() !== year || date.getUTCMonth() !== month - 1 || date.getUTCDate() !== day) {
    return null; // e.g. 2024-13-45 rolled over into another date
  }
  return date.toISOString().slice(0, 10);
}

/**
 * Normalizes a page's published-date string to an ISO 8601 calendar date (YYYY-MM-DD), or null
 * when it cannot be read. Pages publish dates in many shapes ("+0000" offsets,
 * "2024-03-05 10:00:00", "2024-03", "20240305"), and Agent-X builds before the lenient server-side
 * parser rejected the whole clip for anything but strict ISO. The date is kept as the page states
 * it: an ISO-style date prefix is used as written instead of being shifted into UTC.
 */
export function normalizePublishedDate(raw: string | null): string | null {
  const value = raw?.trim();
  if (!value) return null;

  const compact = /^(\d{4})(\d{2})(\d{2})$/.exec(value);
  if (compact) {
    return toIsoDate(Number(compact[1]), Number(compact[2]), Number(compact[3]));
  }

  const isoPrefix = /^(\d{4})-(\d{2})(?:-(\d{2}))?(?=$|[T\s])/.exec(value);
  if (isoPrefix) {
    return toIsoDate(Number(isoPrefix[1]), Number(isoPrefix[2]), Number(isoPrefix[3] ?? '1'));
  }

  // Anything else (RFC 1123, "March 5, 2024", ...) must at least name a four-digit year: Date
  // silently invents one (2001) for strings such as "5 March".
  if (!/\d{4}/.test(value)) return null;

  const parsed = new Date(value);
  if (Number.isNaN(parsed.getTime())) return null;

  // A string with an explicit zone is read in UTC; one without is local wall time as written.
  const hasZone = /(?:Z|GMT|UTC|[+-]\d{2}:?\d{2})$/i.test(value);
  return hasZone
    ? toIsoDate(parsed.getUTCFullYear(), parsed.getUTCMonth() + 1, parsed.getUTCDate())
    : toIsoDate(parsed.getFullYear(), parsed.getMonth() + 1, parsed.getDate());
}

function countWords(text: string): number {
  return text.trim().split(/\s+/).filter(w => w.length > 0).length;
}

// -- Extractors -------------------------------------------------------------

/**
 * Extract the whole page body as markdown text, converted the same way as reader mode. Never its
 * HTML, which holds scripts, styles, hidden inputs (CSRF tokens) and serialized app state.
 */
export function extractFullPage(): ExtractedPage {
  const content = document.body ? nodeToMarkdown(document.body) : '';
  return {
    title: extractTitle(),
    author: extractAuthor(),
    publishedDate: extractPublishedDate(),
    wordCount: countWords(content),
    url: location.href,
    content,
    clipMode: 'full',
  };
}

/** Extract the user's current text selection. */
export function extractSelection(): ExtractedPage {
  const selection = window.getSelection();
  const content = selection?.toString().trim() ?? '';

  if (!content) {
    return {
      title: extractTitle(),
      author: extractAuthor(),
      publishedDate: extractPublishedDate(),
      wordCount: 0,
      url: location.href,
      content: '',
      clipMode: 'selection',
    };
  }

  return {
    title: extractTitle(),
    author: extractAuthor(),
    publishedDate: extractPublishedDate(),
    wordCount: countWords(content),
    url: location.href,
    content,
    clipMode: 'selection',
  };
}

/** Extract article content in reader mode (plaintext to markdown). */
export function extractReaderMode(): ExtractedPage {
  // Attempt to find the main article container
  const article = document.querySelector('article')
    ?? document.querySelector('[role="main"]')
    ?? document.querySelector('main')
    ?? document.body;

  if (!article) {
    return {
      title: extractTitle(),
      author: extractAuthor(),
      publishedDate: extractPublishedDate(),
      wordCount: 0,
      url: location.href,
      content: '',
      clipMode: 'reader',
    };
  }

  const markdown = nodeToMarkdown(article);

  return {
    title: extractTitle(),
    author: extractAuthor(),
    publishedDate: extractPublishedDate(),
    wordCount: countWords(markdown),
    url: location.href,
    content: markdown,
    clipMode: 'reader',
  };
}

// -- Markdown conversion -----------------------------------------------------

/** Elements whose text is never page content: code, templates, and navigation chrome. */
const SKIPPED_TAGS = new Set(['script', 'style', 'noscript', 'template', 'nav', 'footer']);

/** True for elements whose subtree must not contribute text (skipped tags or hidden). */
function isSkipped(el: Element): boolean {
  if (SKIPPED_TAGS.has(el.tagName.toLowerCase()) || el.hasAttribute('hidden')) return true;
  const style = (el as HTMLElement).style;
  return style?.display === 'none' || style?.visibility === 'hidden';
}

/** The text of an element as it is written, without that of skipped descendants. */
function writtenText(node: Node): string {
  if (node.nodeType === Node.TEXT_NODE) return node.textContent ?? '';
  if (node.nodeType !== Node.ELEMENT_NODE || isSkipped(node as Element)) return '';
  if ((node as Element).tagName.toLowerCase() === 'br') return '\n';
  return Array.from(node.childNodes, writtenText).join('');
}

/**
 * Walks the DOM tree and produces simple markdown from its text nodes only (never innerHTML or
 * outerHTML). Which texts share a line follows from how the page displays their elements, as in
 * innerText: inline text runs on, and everything else starts a line of its own. Tag names alone
 * would not do, because a style sheet can set two spans apart without a blank between them.
 */
function nodeToMarkdown(root: Node): string {
  let markdown = '';
  let line = ''; // the text read since the last block ended; only <br> puts a line break in it
  let marker = ''; // what the next block starts with: a heading's or a list item's
  let listDepth = 0;
  let afterListItem = false;
  let betweenCells = false;

  function add(block: string, isListItem: boolean): void {
    if (markdown) markdown += isListItem && afterListItem ? '\n' : '\n\n';
    markdown += block;
    afterListItem = isListItem;
  }

  function endBlock(): void {
    const text = line
      .replace(/[^\S\n]+/g, ' ')
      .replace(/ ?\n ?/g, '\n')
      .replace(/\n{3,}/g, '\n\n')
      .trim();
    line = '';
    betweenCells = false;
    if (!text) return;

    if (listDepth > 0) {
      const indent = '  '.repeat(listDepth);
      add((marker ? indent.slice(2) + marker : indent) + text.replace(/\n/g, `\n${indent}`), true);
    } else {
      add(marker + text, false);
    }
    marker = '';
  }

  function walkChildren(el: Element): void {
    for (const child of Array.from(el.childNodes)) {
      walk(child);
    }
  }

  function walk(node: Node): void {
    if (node.nodeType === Node.TEXT_NODE) {
      const text = (node.textContent ?? '').replace(/\s+/g, ' ');
      if (betweenCells && text.trim()) {
        line = `${line.trimEnd()} | `;
        betweenCells = false;
      }
      line += text;
      return;
    }

    if (node.nodeType !== Node.ELEMENT_NODE) return;

    const el = node as Element;
    if (isSkipped(el)) return;

    const tag = el.tagName.toLowerCase();
    const heading = /^h([1-6])$/.exec(tag);
    if (heading) {
      endBlock();
      line = writtenText(el).replace(/\s+/g, ' ');
      marker = `${'#'.repeat(Number(heading[1]))} `;
      endBlock();
      marker = '';
      return;
    }

    if (tag === 'li') {
      endBlock();
      listDepth++;
      marker = '- ';
      walkChildren(el);
      endBlock();
      marker = '';
      listDepth--;
      return;
    }

    if (tag === 'pre') {
      endBlock();
      const code = writtenText(el).replace(/^\n|\s+$/g, '');
      const fence = code.includes('```') ? '````' : '```';
      if (code.trim()) add(`${fence}\n${code}\n${fence}`, false);
      return;
    }

    if (tag === 'br') {
      line += '\n';
      return;
    }

    const display = getComputedStyle(el).display;
    if (display === 'inline' || display === 'contents') {
      walkChildren(el);
    } else if (display === 'table-cell') {
      betweenCells = line.trim().length > 0;
      walkChildren(el);
    } else if (display.startsWith('inline')) {
      line += ' ';
      walkChildren(el);
      line += ' ';
    } else {
      endBlock();
      walkChildren(el);
      endBlock();
    }
  }

  walk(root);
  endBlock();
  return markdown;
}
