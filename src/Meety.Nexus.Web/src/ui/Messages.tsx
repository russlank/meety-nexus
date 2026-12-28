import { useEffect, useMemo, useState, type ReactNode } from 'react';
import {
  AvatarStack,
  Button,
  ChatLayout,
  EmptyState,
  ErrorMessage,
  IconButton,
  ListHeader,
} from '@meety-labs/ui';
import { keepListSize, readListSize } from './listSize';
import { ListTop, Unfolded } from './ListTop';
import { mentionSuggester } from './mentionSuggestions';
import type { Client, Contact, ConversationsState } from '../app';
import { ChannelBrowser } from './ChannelBrowser';
import { PaneHeader, TimelineView, type TimelineActions } from './Conversation';
import { ConversationLine } from './ConversationLine';
import { isHuddleNow } from './huddleNow';
import { DirectDetails } from './DirectDetails';
import { GroupMembers } from './GroupMembers';
import { HuddleBar } from './HuddleBar';
import { Icon } from './icons';
import { appPictureAddress } from './contactView';
import { NewConversation } from './NewConversation';
import { PersonAvatar } from './PersonAvatar';
import { archivedText, chatTitle, removedText } from './texts';
import { useAction } from './useAction';

/** What the middle shows; `members` are the details of a direct conversation, too. */
export type ShownChat =
  { mode: 'chat' | 'members'; id: string } | { mode: 'new' } | { mode: 'channels' } | null;

/**
 * The conversations of the user: the list at the start, one of them in the middle (or its members,
 * or a new one), and a thread at the end. Holds what the page needs from the client and gives the
 * views only data and callbacks.
 */
export function MessagesPage({
  client,
  me,
  state,
  contacts,
  connected,
  shown,
  onShow,
  notices,
  filesOn,
}: {
  client: Client;
  me: string;
  state: ConversationsState;
  contacts: readonly Contact[] | null;
  connected: boolean;
  shown: ShownChat;
  onShow: (shown: ShownChat) => void;
  notices: ReactNode;
  /** The server takes files in messages. */
  filesOn: boolean;
}) {
  // Only what the layout begins with: it keeps the size itself from then on.
  const [listSize] = useState(readListSize);
  const openId = shown && 'id' in shown ? shown.id : null;
  useEffect(() => (openId ? client.openConversation(openId) : undefined), [client, openId]);
  useEffect(() => client.watchContacts(), [client]);
  useEffect(() => client.watchOnline(), [client]);
  /** The thread beside a conversation: it belongs to that conversation only. */
  const [threadOf, setThreadOf] = useState<{ chat: string; root: string } | null>(null);
  const root =
    threadOf && threadOf.chat === openId && shown?.mode === 'chat' ? threadOf.root : null;
  useEffect(() => (root ? client.openThread(root) : undefined), [client, root, openId]);
  const listing = useAction();
  const starting = useAction();
  const chat = state.open?.id === openId ? state.open : null;
  const details = chat?.details ?? null;
  const names = useMemo(
    () => new Map(details?.members.map(({ user }) => [user.id, user.displayName]) ?? []),
    [details],
  );
  const title = details ? chatTitle(details, me) : '';
  const mentions = useMemo(
    () =>
      details
        ? {
            me: details.members.find(({ user }) => user.id === me)?.user.loginName,
            channel: details.kind === 'channel',
          }
        : undefined,
    [details, me],
  );
  const suggestMentions = useMemo(
    () => (details ? mentionSuggester(details.members, me, details.kind === 'channel') : undefined),
    [details, me],
  );
  const closed =
    details?.kind === 'direct' && details.members.some(({ user }) => user.id !== me && user.removed)
      ? removedText
      : details?.channel?.archivedAt
        ? archivedText
        : undefined;
  // Conversations with a running huddle come first, once: otherwise the huddle is easy to miss.
  const list = state.list ?? [];
  const running = isHuddleNow;
  const huddlesNow = list.filter(running);
  const channels = list.filter((item) => item.kind === 'channel' && !running(item));
  const others = list.filter((item) => item.kind !== 'channel' && !running(item));
  const line = (item: (typeof others)[number]) => (
    <li key={item.id}>
      <ConversationLine
        item={item}
        me={me}
        selected={item.id === openId}
        onSelect={() => onShow({ mode: 'chat', id: item.id })}
      />
    </li>
  );
  const huddle = details?.activeHuddle ?? null;
  const huddles =
    client.joinsHuddles && (details?.kind === 'group' || details?.kind === 'channel') && !closed;
  const thread = root && chat?.thread?.root === root ? chat.thread : null;
  const closeThread = () => setThreadOf(null);

  const actions = (inThread: boolean): TimelineActions => ({
    onOlder: () => client.olderMessages(inThread),
    onSend: (text) => client.sendMessage(text, inThread),
    onResend: (requestId) => client.resendMessage(requestId, inThread),
    onDiscard: (requestId) => client.discardMessage(requestId, inThread),
    onTyped: () => client.typed(inThread),
    draft: { key: client.draftKey(inThread) ?? '', text: client.draft(inThread) },
    onDraft: (text) => client.keepDraft(text, inThread),
    onEdit: (messageId, revision, text, keep) =>
      client.editMessage(messageId, revision, text, keep, inThread),
    onAttachToEdit: filesOn ? (files) => client.attachToEdit(files, inThread) : undefined,
    onDetachFromEdit: (key) => client.detachFromEdit(key, inThread),
    onRetryFiles: (inEdit) => client.retryFiles(inThread, inEdit),
    onLeaveOutFiles: (inEdit) => client.leaveOutFailedFiles(inThread, inEdit),
    onEndEdit: () => client.endEdit(inThread),
    onDelete: client.deleteMessage,
    onReact: client.react,
    fileUrl: (attachmentId, inline) => client.attachmentUrl(openId ?? '', attachmentId, inline),
    previewImageUrl: (previewId) => client.previewImageUrl(openId ?? '', previewId),
    appPicture: (app) => appPictureAddress(openId ?? '', app.id, app.picture),
    copy: client.copy,
    onAttach: filesOn ? (files) => client.attachFiles(files, inThread) : undefined,
    onDetach: (key) => client.detachFile(key, inThread),
  });

  const main =
    shown === null ? (
      <EmptyState>Choose a conversation, or start a new one.</EmptyState>
    ) : shown.mode === 'new' ? (
      <div className="chatform">
        <NewConversation
          client={client}
          contacts={contacts}
          connected={connected}
          onBack={() => onShow(null)}
          onStarted={(id) => onShow({ mode: 'chat', id })}
        />
      </div>
    ) : shown.mode === 'channels' ? (
      <div className="chatform">
        <ChannelBrowser
          client={client}
          connected={connected}
          creates={client.createsChannels}
          onBack={() => onShow(null)}
          onOpen={(id) => onShow({ mode: 'chat', id })}
        />
      </div>
    ) : shown.mode === 'members' && chat && details?.kind === 'direct' ? (
      <div className="chatform">
        <DirectDetails
          client={client}
          id={chat.id}
          details={details}
          me={me}
          connected={connected}
          onBack={() => onShow({ mode: 'chat', id: chat.id })}
          onGone={() => onShow(null)}
        />
      </div>
    ) : shown.mode === 'members' && chat && details ? (
      <div className="chatform">
        <GroupMembers
          client={client}
          chat={chat}
          details={details}
          me={me}
          contacts={contacts}
          connected={connected}
          onBack={() => onShow({ mode: 'chat', id: chat.id })}
          onLeft={() => onShow(null)}
        />
      </div>
    ) : chat ? (
      <TimelineView
        mentions={mentions}
        owner={details?.role === 'owner'}
        label={title || 'Conversation'}
        header={
          <PaneHeader
            title={title}
            subtitle={details?.channel?.topic ?? undefined}
            onBack={() => onShow(null)}
            backLabel="Back to conversations"
          >
            {huddles && !huddle && chat && (
              <IconButton
                label="Start huddle"
                icon={<Icon name="huddle" />}
                disabled={!connected || starting.busy}
                onClick={() => void starting.run(() => client.startHuddle(chat.id))}
              />
            )}
            {(details?.kind === 'group' || details?.kind === 'channel') && (
              <Button onClick={() => onShow({ mode: 'members', id: chat.id })}>
                <span className="members">
                  <AvatarStack more={Math.max(0, details.members.length - 3)}>
                    {details.members.slice(0, 3).map(({ user }) => (
                      <PersonAvatar key={user.id} person={user} size="small" stacked />
                    ))}
                  </AvatarStack>
                  <span className="members-text">{`Members (${details.members.length})`}</span>
                </span>
              </Button>
            )}
            {details?.kind === 'direct' && (
              <IconButton
                label="Conversation details"
                icon={<Icon name="info" />}
                onClick={() => onShow({ mode: 'members', id: chat.id })}
              />
            )}
          </PaneHeader>
        }
        timeline={chat}
        me={me}
        names={names}
        suggestMentions={suggestMentions}
        connected={connected}
        placeholder={title ? `Message ${title}` : 'Message'}
        onOpenThread={(message) => setThreadOf({ chat: chat.id, root: message })}
        closed={closed}
        actions={actions(false)}
        bar={
          !huddle || !details ? (
            starting.problem && <ErrorMessage>{starting.problem}</ErrorMessage>
          ) : (
            <HuddleBar
              huddle={huddle}
              members={details.members}
              owner={details.role === 'owner'}
              connected={connected}
              onJoin={client.joinsHuddles ? () => client.joinHuddle(huddle.id) : undefined}
              onEnd={() => client.endHuddle(huddle.id)}
              guests={
                client.huddleGuests
                  ? {
                      copyLink: () => client.copyGuestLink(huddle.id),
                      withdrawLinks: () => client.withdrawGuestLinks(huddle.id),
                      remove: () => client.removeGuests(huddle.id),
                    }
                  : undefined
              }
            />
          )
        }
      />
    ) : (
      <EmptyState>Loading…</EmptyState>
    );

  return (
    <ChatLayout
      top={notices}
      shown={shown === null ? 'sidebar' : thread ? 'side' : 'main'}
      sidebarLabel="Conversations"
      sidebarSize={listSize}
      onSidebarSize={keepListSize}
      sidebar={
        <>
          <ListTop
            unread={state.unread}
            onNew={() => onShow({ mode: 'new' })}
            onChannels={() => onShow({ mode: 'channels' })}
          />
          <Unfolded>
            {!state.list && <EmptyState>Loading…</EmptyState>}
            {state.list?.length === 0 && <EmptyState>No conversations yet.</EmptyState>}
          </Unfolded>
          {huddlesNow.length > 0 && (
            <>
              <ListHeader>Huddles now</ListHeader>
              <ul className="conversations" aria-label="Huddles now">
                {huddlesNow.map(line)}
              </ul>
            </>
          )}
          {channels.length > 0 && (
            <>
              <ListHeader>Channels</ListHeader>
              <ul className="conversations" aria-label="Channels">
                {channels.map(line)}
              </ul>
              {others.length > 0 && <ListHeader>Direct and groups</ListHeader>}
            </>
          )}
          {others.length > 0 && (
            <ul className="conversations" aria-label="Direct and groups">
              {others.map(line)}
            </ul>
          )}
          <Unfolded>
            {state.more && (
              <Button
                disabled={listing.busy}
                onClick={() => void listing.run(client.moreConversations)}
              >
                Show more
              </Button>
            )}
            <ErrorMessage>{listing.problem}</ErrorMessage>
          </Unfolded>
        </>
      }
      main={main}
      sideLabel="Thread"
      side={
        thread &&
        chat && (
          <TimelineView
            mentions={mentions}
            owner={details?.role === 'owner'}
            label="Thread"
            thread
            header={
              <PaneHeader title="Thread" subtitle={title}>
                <IconButton
                  label="Close thread"
                  icon={<Icon name="close" />}
                  onClick={closeThread}
                />
              </PaneHeader>
            }
            timeline={thread}
            me={me}
            names={names}
            suggestMentions={suggestMentions}
            connected={connected}
            placeholder="Reply…"
            closed={closed}
            actions={actions(true)}
          />
        )
      }
    />
  );
}
