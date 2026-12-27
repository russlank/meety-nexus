import type { ConversationSummary } from '../app';

/** A group or channel with a huddle under way: listed first, marked, and told on the Messages page button. */
export function isHuddleNow({
  kind,
  activeHuddle,
}: Pick<ConversationSummary, 'kind' | 'activeHuddle'>) {
  return kind !== 'direct' && !!activeHuddle;
}
