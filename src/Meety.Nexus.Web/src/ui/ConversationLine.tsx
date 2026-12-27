import { Avatar, AvatarStack, ConversationItem, plainMessage } from '@meety-labs/ui';
import type { ChatMessage, ConversationSummary } from '../app';
import { isHuddleNow } from './huddleNow';
import { Icon } from './icons';
import { PersonAvatar } from './PersonAvatar';
import { conversationTitle, filesText, huddleEntryText, huddlePeopleText, whenText } from './texts';

/** The people of a conversation, its name, the newest message and what is unread. */
export function ConversationLine({
  item,
  me,
  selected,
  onSelect,
}: {
  item: ConversationSummary;
  me: string;
  selected: boolean;
  onSelect: () => void;
}) {
  const { name, others, members, last, unread, kind } = item;
  const title = conversationTitle(name ?? null, others, members, kind);
  const who = !last
    ? ''
    : last.author?.id === me
      ? 'You: '
      : kind !== 'direct' && (last.author ?? last.app)
        ? `${last.author?.displayName ?? last.app?.name}: `
        : '';
  const huddle = item.activeHuddle;
  const preview = huddle
    ? huddle.state === 'starting'
      ? 'Huddle starting…'
      : `${huddle.youAreIn ? 'You are in the huddle' : 'Huddle now'} · ${huddlePeopleText(huddle.count, huddle.guests)}`
    : !last
      ? 'No messages yet.'
      : last.deletedAt
        ? `${who}This message was deleted.`
        : last.kind === 'huddle' && last.huddle
          ? huddleEntryText(last.huddle)
          : `${who}${last.kind === 'text' ? textOf(last) : 'Not supported here.'}`;
  const [other] = others;
  const avatars =
    kind === 'channel' ? (
      <Avatar name={name ?? title} toneKey={item.id} size="compact" />
    ) : kind === 'direct' && other ? (
      <PersonAvatar person={other} size="compact" />
    ) : others.length > 0 ? (
      <AvatarStack more={Math.max(0, members - 1 - others.length)}>
        {others.map((person) => (
          <PersonAvatar key={person.id} person={person} size="small" stacked />
        ))}
      </AvatarStack>
    ) : (
      <Avatar name={title} toneKey={item.id} size="compact" />
    );
  return (
    <ConversationItem
      title={title}
      preview={preview}
      avatars={avatars}
      time={last ? whenText(last.createdAt) : undefined}
      unread={unread}
      selected={selected}
      live={isHuddleNow(item) ? { icon: <Icon name="huddle" />, label: 'Huddle now' } : undefined}
      onSelect={onSelect}
    />
  );
}

/** The text without its formatting, or the files of a message without text. */
function textOf({ text, attachments = [] }: ChatMessage) {
  return text || attachments.length === 0
    ? plainMessage(text ?? '')
    : filesText(attachments.map(({ name }) => name));
}
