/**
 * The hosts "All Tabs" needs to read tabs other than the one the toolbar button was clicked on. The
 * popup asks for them and the worker gives them back when the tabs were read, so the extension has
 * no standing access to every site.
 */
export const ALL_SITES = { origins: ['http://*/*', 'https://*/*'] };
