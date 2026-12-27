import { useState } from 'react';
import {
  Button,
  ErrorMessage,
  IconButton,
  ListHeader,
  PersonList,
  PersonRow,
  Switch,
  Tag,
  TextField,
} from '@meety-labs/ui';
import type { ChatState, Client, Contact, ConversationDetails } from '../app';
import { ChannelApps } from './ChannelApps';
import { ConversationActions } from './ConversationActions';
import { NotifyChoice } from './NotifyChoice';
import { Icon } from './icons';
import { channelNameLength, topicLength } from './ChannelBrowser';
import { groupNameLength } from './NewConversation';
import { PeoplePicker } from './PeoplePicker';
import { PersonAvatar } from './PersonAvatar';
import { useOnline } from './presence';
import { chatTitle } from './texts';
import { useAction } from './useAction';

/** Everybody sees the members of a group or channel; owners change them, and the name, topic and
 * archive of a channel. */
export function GroupMembers({
  client,
  chat,
  details,
  me,
  contacts,
  connected,
  onBack,
  onLeft,
}: {
  client: Client;
  chat: ChatState;
  details: ConversationDetails;
  me: string;
  contacts: readonly Contact[] | null;
  connected: boolean;
  onBack: () => void;
  /** After leaving or deleting. */
  onLeft: () => void;
}) {
  const online = useOnline();
  const { id } = chat;
  const owner = details.role === 'owner';
  const [name, setName] = useState(details.name ?? '');
  const channel = details.kind === 'channel' ? details.channel : null;
  const [topic, setTopic] = useState(channel?.topic ?? '');
  const action = useAction();
  const canChange = connected && !action.busy;
  const title = chatTitle(details, me);

  return (
    <div className="members-page">
      <div className="header">
        <IconButton label="Back to the conversation" icon={<Icon name="back" />} onClick={onBack} />
        <h2 className="chattitle">{title}</h2>
      </div>
      {owner && (
        <form
          className="rename"
          onSubmit={(event) => {
            event.preventDefault();
            void action.run(() =>
              client.changeConversation(id, {
                name: name.trim(),
                ...(channel && { topic: topic.trim() }),
              }),
            );
          }}
        >
          <TextField
            label={channel ? 'Channel name' : 'Group name'}
            value={name}
            maxLength={channel ? channelNameLength : groupNameLength}
            required={!!channel}
            onChange={(event) => setName(event.target.value)}
          />
          {channel && (
            <TextField
              label="Topic"
              value={topic}
              maxLength={topicLength}
              onChange={(event) => setTopic(event.target.value)}
            />
          )}
          <Button
            type="submit"
            disabled={
              !canChange ||
              (name.trim() === (details.name ?? '') && topic.trim() === (channel?.topic ?? ''))
            }
          >
            Save
          </Button>
        </form>
      )}
      {!owner && channel?.topic && <p className="topic">{channel.topic}</p>}
      {channel && (
        <label className="switchline">
          <Switch
            checked={channel.archivedAt !== null}
            disabled={!owner || !canChange}
            onChange={(event) =>
              void action.run(() => client.archiveChannel(id, event.target.checked))
            }
          />
          Archived: read, not written in
        </label>
      )}
      <label className="switchline">
        <Switch
          checked={details.history === 'all'}
          disabled={!owner || !canChange}
          onChange={(event) =>
            void action.run(() =>
              client.changeConversation(id, { history: event.target.checked ? 'all' : 'joined' }),
            )
          }
        />
        New members see earlier messages
      </label>
      <ErrorMessage>{action.problem}</ErrorMessage>
      <ListHeader count={details.members.length}>Members</ListHeader>
      <PersonList label="Members">
        {details.members.map(({ user, role }) => {
          const mine = user.id === me;
          return (
            <PersonRow
              key={user.id}
              title={mine ? `${user.displayName} (you)` : user.displayName}
              subtitle={
                role === 'owner' || online.has(user.id) ? (
                  <>
                    {role === 'owner' && <Tag>Owner</Tag>}
                    {online.has(user.id) && <span className="online">Connected</span>}
                  </>
                ) : undefined
              }
              avatar={<PersonAvatar person={user} size="compact" />}
              actions={
                owner &&
                !mine && (
                  <span className="actions start">
                    <Button
                      disabled={!canChange}
                      onClick={() =>
                        void action.run(() =>
                          client.setMemberRole(id, user.id, role === 'owner' ? 'member' : 'owner'),
                        )
                      }
                    >
                      {role === 'owner' ? 'Make member' : 'Make owner'}
                    </Button>
                    <Button
                      variant="danger"
                      disabled={!canChange}
                      onClick={() => void action.run(() => client.removeMember(id, user.id))}
                    >
                      Remove
                    </Button>
                  </span>
                )
              }
            />
          );
        })}
      </PersonList>
      {owner && (
        <PeoplePicker
          client={client}
          contacts={contacts}
          chosen={details.members.map(({ user }) => user)}
          onChoose={(person) => void action.run(() => client.addMembers(id, [person.id]))}
        />
      )}
      {channel && <ChannelApps client={client} id={id} owner={owner} connected={connected} />}
      <NotifyChoice client={client} id={id} details={details} connected={connected} />
      <ConversationActions
        client={client}
        id={id}
        details={details}
        me={me}
        connected={connected}
        onGone={onLeft}
      />
    </div>
  );
}
