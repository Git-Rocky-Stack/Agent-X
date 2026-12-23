/** What became of one tab in "All Tabs". */
export interface TabClipResult {
  title: string;
  url: string;
  status: 'clipped' | 'skipped' | 'error';
  error?: string;
}

/**
 * Sums the tabs up in a line for the popup. The reasons why tabs were not sent are part of it: they
 * are usually one and the same, such as a token that is no longer accepted, and tell what to do.
 */
export function describeTabResults(results: TabClipResult[]): { tone: 'go' | 'hold' | 'fault'; text: string } {
  const sent = results.filter((result) => result.status === 'clipped').length;
  const skipped = results.filter((result) => result.status === 'skipped').length;
  const failures = results.filter((result) => result.status === 'error');

  const parts = [`Tabs in the Smart Inbox: ${sent} of ${results.length}.`];
  if (skipped > 0) parts.push(`Without text or access: ${skipped}.`);
  if (failures.length > 0) {
    parts.push(`Not sent: ${failures.length}.`, ...new Set(failures.flatMap((failure) => failure.error ?? [])));
  }

  return { tone: sent === 0 ? 'fault' : sent < results.length ? 'hold' : 'go', text: parts.join(' ') };
}
