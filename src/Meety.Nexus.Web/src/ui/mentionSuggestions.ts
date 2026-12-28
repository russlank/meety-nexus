import type { MentionSuggestion } from '@meety-labs/ui';

interface Named {
  user: { id: string; loginName: string; displayName: string; removed?: boolean };
}

/** The most suggestions shown at once. */
const most = 8;

/**
 * People to mention for what was typed after `@`: members other than the own user, whose login name
 * or a word of their display name begins with it; in a channel also `@channel` and `@here`.
 */
export function mentionSuggester(members: readonly Named[], me: string, channel: boolean) {
  const people = members
    .filter(({ user }) => user.id !== me && !user.removed)
    .map(({ user }) => ({ name: user.loginName, label: user.displayName }));
  const everybody: MentionSuggestion[] = channel
    ? [
        { name: 'channel', label: 'Everybody in the channel' },
        { name: 'here', label: 'Everybody online' },
      ]
    : [];
  return (query: string): MentionSuggestion[] => {
    const typed = query.toLocaleLowerCase();
    const fits = ({ name, label }: MentionSuggestion) =>
      name.toLocaleLowerCase().startsWith(typed) ||
      (label ?? '')
        .toLocaleLowerCase()
        .split(/\s+/)
        .some((word) => word.startsWith(typed));
    return [...people.filter(fits), ...everybody.filter(fits)].slice(0, most);
  };
}
