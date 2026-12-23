/**
 * Popup Script - UI logic for the Agent-X Web Clipper popup.
 *
 * Security: ALL dynamic content uses textContent or DOM APIs.
 * NEVER uses innerHTML, eval(), or Function() constructor.
 */

// -- Elements -----------------------------------------------------------------

const connectionLed = byId('connectionLed', HTMLElement);
const connectionText = byId('connectionText', HTMLElement);
const connectionNote = byId('connectionNote', HTMLElement);
const clipResult = byId('clipResult', HTMLElement);
const pairing = byId('pairing', HTMLElement);
const pairingForm = byId('pairingForm', HTMLFormElement);
const pairResult = byId('pairResult', HTMLElement);
const tokenField = byId('apiToken', HTMLInputElement);
const pairKey = byId('pair', HTMLButtonElement);
const unpairKey = byId('unpair', HTMLButtonElement);
const recent = byId('recent', HTMLElement);
const clipList = byId('clipList', HTMLElement);

const clipKeys: Record<ClipMode | 'tabs', HTMLButtonElement> = {
  full: byId('clipFull', HTMLButtonElement),
  selection: byId('clipSelection', HTMLButtonElement),
  reader: byId('clipReader', HTMLButtonElement),
  tabs: byId('clipAllTabs', HTMLButtonElement),
};

const API_TOKEN_KEY = 'apiToken';

const MODE_NAMES: Record<ClipMode, string> = {
  full: 'Full page',
  selection: 'Selection',
  reader: 'Reader mode',
};

// -- Types ------------------------------------------------------------------

type ClipMode = 'full' | 'selection' | 'reader';

/** What an LED shows: working or healthy, waiting or partly done, a fault. Dark means off. */
type Tone = 'go' | 'hold' | 'fault' | 'off';

interface RecentClip {
  title: string;
  url: string;
  mode: string;
  timestamp: number;
}

interface ExtensionResponse {
  success: boolean;
  data?: {
    connected?: boolean;
    paired?: boolean;
    status?: string;
    [key: string]: unknown;
  };
  error?: string;
}

// -- Start ------------------------------------------------------------------

clipKeys.full.addEventListener('click', () => void clipPage('full'));
clipKeys.selection.addEventListener('click', () => void clipPage('selection'));
clipKeys.reader.addEventListener('click', () => void clipPage('reader'));
clipKeys.tabs.addEventListener('click', () => void clipAllTabs());
unpairKey.addEventListener('click', () => void unpair());
tokenField.addEventListener('input', () => { pairKey.disabled = tokenField.value.trim().length === 0; });
pairingForm.addEventListener('submit', (event) => {
  event.preventDefault();
  void pair();
});

void checkConnection();
void loadRecentClips();

// -- Connection -------------------------------------------------------------

/**
 * Shows whether Agent-X is running and accepts this extension, and only what that state calls for:
 * the clip keys work while it is paired, and the pairing section shows while it is not.
 */
async function checkConnection(): Promise<void> {
  const [response, hasToken] = await Promise.all([sendMessage({ action: 'checkConnection' }), isTokenStored()]);
  const running = response?.success === true && response.data?.connected === true;
  const paired = running && response?.data?.paired === true;

  if (paired) {
    showConnection('go', 'Connected', '');
  } else if (running) {
    showConnection('hold', 'Not paired', '');
  } else {
    showConnection('off', 'Not running', 'Start Agent-X and switch on Local API in its Settings, then open this window again.');
  }

  pairing.hidden = paired || (!running && hasToken);
  unpairKey.hidden = !hasToken || !pairing.hidden;
  enableClipKeys(paired);
}

function showConnection(tone: Tone, text: string, note: string): void {
  connectionLed.className = ledClass(tone);
  connectionText.textContent = text;
  connectionNote.textContent = note;
  connectionNote.hidden = note.length === 0;
}

async function isTokenStored(): Promise<boolean> {
  try {
    const stored = await chrome.storage.local.get<{ apiToken?: string }>(API_TOKEN_KEY);
    return Boolean(stored.apiToken);
  } catch {
    return false;
  }
}

// -- Pairing ----------------------------------------------------------------

/**
 * The background worker checks the token against Agent-X's authenticated /api/auth/check route, so
 * "Paired" is only shown for a token Agent-X accepted.
 */
async function pair(): Promise<void> {
  pairKey.disabled = true;
  const response = await sendMessage({ action: 'pair', token: tokenField.value });
  await checkConnection();

  if (!response?.success) {
    pairKey.disabled = false;
    show(pairResult, 'fault', response?.error ?? 'The token was not saved. Try again.');
    return;
  }

  tokenField.value = '';
  if (response.data?.status === 'unverified') {
    show(clipResult, 'hold', 'The token is saved. It will be checked when Agent-X is running.');
  } else {
    show(clipResult, 'go', 'Paired with Agent-X.');
  }
}

async function unpair(): Promise<void> {
  const response = await sendMessage({ action: 'pair', token: '' });
  await checkConnection();
  if (response?.success) {
    hide(clipResult);
    tokenField.focus();
  } else {
    show(clipResult, 'fault', 'The token was not removed. Try again.');
  }
}

// -- Clipping ---------------------------------------------------------------

async function clipPage(mode: ClipMode): Promise<void> {
  await run('Reading the page', async () => {
    const response = await sendMessage({ action: 'clipPage', mode });
    if (response?.success) {
      show(clipResult, 'go', 'The page is in the Smart Inbox.');
    } else {
      show(clipResult, 'fault', response?.error ?? 'The page was not sent. Try again.');
    }
  });
}

/** Hosts "All Tabs" needs to read tabs other than the one the toolbar button was clicked on. */
const ALL_SITES = { origins: ['http://*/*', 'https://*/*'] };

/**
 * Asks for the optional all-sites host permission. It is the first await in the click handler so
 * it still runs inside the user gesture the browser requires; a permission that is already granted
 * resolves without a prompt. If the user declines, only tabs the extension may already read are
 * clipped and the rest are reported as skipped.
 */
async function requestAllSitesAccess(): Promise<void> {
  try {
    await chrome.permissions.request(ALL_SITES);
  } catch {
    // Unavailable in this browser: carry on with whatever access the extension already has.
  }
}

async function clipAllTabs(): Promise<void> {
  await requestAllSitesAccess();

  await run('Reading the tabs', async () => {
    const response = await sendMessage({ action: 'clipAllTabs' });
    if (!response?.success || !Array.isArray(response.data)) {
      show(clipResult, 'fault', response?.error ?? 'The tabs were not sent. Try again.');
      return;
    }

    const results = response.data as { status: string }[];
    const count = (status: string): number => results.filter((result) => result.status === status).length;
    const sent = count('clipped');
    const skipped = count('skipped');
    const failed = count('error');

    const parts = [`Tabs in the Smart Inbox: ${sent} of ${results.length}.`];
    if (skipped > 0) parts.push(`Without text or access: ${skipped}.`);
    if (failed > 0) parts.push(`Not sent: ${failed}.`);
    show(clipResult, sent === 0 ? 'fault' : sent < results.length ? 'hold' : 'go', parts.join(' '));
  });
}

/** Runs one clip at a time: the keys wait while it does, and the list is read again afterwards. */
async function run(progress: string, work: () => Promise<void>): Promise<void> {
  enableClipKeys(false);
  show(clipResult, 'hold', progress);
  try {
    await work();
    await loadRecentClips();
  } finally {
    enableClipKeys(true);
  }
}

function enableClipKeys(enabled: boolean): void {
  for (const key of Object.values(clipKeys)) {
    key.disabled = !enabled;
  }
}

// -- Results ----------------------------------------------------------------

/** Shows a result beside the key that caused it. It stays until the next one. */
function show(line: HTMLElement, tone: Tone, text: string): void {
  // Screen readers interrupt for a fault and announce the rest politely (AX-QA-015).
  line.setAttribute('role', tone === 'fault' ? 'alert' : 'status');
  line.setAttribute('aria-live', tone === 'fault' ? 'assertive' : 'polite');

  const led = document.createElement('span');
  led.className = ledClass(tone);
  const words = document.createElement('span');
  words.textContent = text;

  line.hidden = false;
  line.replaceChildren(led, words);
}

function hide(line: HTMLElement): void {
  line.hidden = true;
  line.replaceChildren();
}

function ledClass(tone: Tone): string {
  return tone === 'off' ? 'led' : `led led-${tone}`;
}

// -- Recent clips -----------------------------------------------------------

async function loadRecentClips(): Promise<void> {
  try {
    const stored = await chrome.storage.local.get<{ recentClips?: RecentClip[] }>('recentClips');
    const clips = stored.recentClips ?? [];
    recent.hidden = clips.length === 0;
    clipList.replaceChildren(...clips.map(createClipRow));
  } catch {
    recent.hidden = true; // Nothing depends on the list.
  }
}

function createClipRow(clip: RecentClip): HTMLLIElement {
  const row = document.createElement('li');
  row.className = 'clip';
  row.title = clip.url;

  const title = document.createElement('div');
  title.className = 'clip-title';
  title.textContent = clip.title || clip.url || 'Untitled';

  const facts = document.createElement('div');
  facts.className = 'clip-facts';
  facts.textContent = [siteOf(clip.url), modeName(clip.mode), formatTimeAgo(clip.timestamp)]
    .filter((fact) => fact.length > 0)
    .join(', ');

  row.append(title, facts);
  return row;
}

function siteOf(url: string): string {
  try {
    return new URL(url).hostname.replace(/^www\./, '');
  } catch {
    return '';
  }
}

function modeName(mode: string): string {
  return mode in MODE_NAMES ? MODE_NAMES[mode as ClipMode] : '';
}

function formatTimeAgo(timestamp: number): string {
  const minutes = Math.floor((Date.now() - timestamp) / 60_000);
  if (minutes < 1) return 'just now';
  if (minutes < 60) return `${minutes}m ago`;
  const hours = Math.floor(minutes / 60);
  return hours < 24 ? `${hours}h ago` : `${Math.floor(hours / 24)}d ago`;
}

// -- Helpers ----------------------------------------------------------------

/** Every element is in popup.html; one that is missing or of another kind is a mistake there. */
function byId<T extends HTMLElement>(id: string, kind: new () => T): T {
  const element = document.getElementById(id);
  if (!(element instanceof kind)) {
    throw new Error(`popup.html has no ${kind.name} with the id "${id}"`);
  }

  return element;
}

/** Resolves to undefined when the background worker gives no answer. */
function sendMessage(message: { action: string; mode?: string; token?: string }): Promise<ExtensionResponse | undefined> {
  return new Promise((resolve) => {
    chrome.runtime.sendMessage(message, (response: ExtensionResponse | undefined) => {
      if (chrome.runtime.lastError) {
        console.warn('Agent-X Web Clipper: the worker did not answer', chrome.runtime.lastError.message);
      }

      resolve(response);
    });
  });
}
