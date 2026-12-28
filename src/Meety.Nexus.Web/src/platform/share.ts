/**
 * What another app shared into the installed web app: the browser opens `/` with `title`, `text`
 * and `url` (see `share_target` in the manifest). Taken once: the address is cleaned at once, so a
 * reload shares nothing again.
 * @returns the text for a message, or `null` if nothing was shared.
 */
export function takeShared(
  location: Pick<Location, 'search' | 'hash' | 'pathname'>,
  history: Pick<History, 'replaceState'>,
): string | null {
  const query = new URLSearchParams(location.search);
  const parts = ['title', 'text', 'url'].map((name) => query.get(name)?.trim() ?? '');
  if (parts.every((part) => part === '')) return null;
  history.replaceState(null, '', `${location.pathname}${location.hash}`);
  const [title = '', text = '', url = ''] = parts;
  // Apps put the address in the text, or only in `url`; the title is often the text again.
  const lines = [
    title && !text.includes(title) ? title : '',
    text,
    url && !text.includes(url) ? url : '',
  ].filter((line) => line !== '');
  return lines.join('\n');
}
