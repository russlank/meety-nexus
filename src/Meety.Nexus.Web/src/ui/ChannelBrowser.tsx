import { useEffect, useState } from 'react';
import {
  Avatar,
  Button,
  EmptyState,
  ErrorMessage,
  IconButton,
  PersonList,
  PersonRow,
  Switch,
  Tag,
  TextField,
} from '@meety-labs/ui';
import type { ChannelPage, Client, FoundChannel } from '../app';
import { Icon } from './icons';
import { useAction } from './useAction';

/** The longest channel name and topic, as the server allows them. */
export const channelNameLength = 80;
export const topicLength = 250;

/** How long typing rests before the search goes out, in milliseconds. */
const searchPause = 300;

/** Public channels to find and join, and the own private ones; a new channel for those who may. */
export function ChannelBrowser({
  client,
  connected,
  creates,
  onBack,
  onOpen,
}: {
  client: Client;
  connected: boolean;
  /** Whether the own user may create channels. */
  creates: boolean;
  onBack: () => void;
  /** A channel the user is a member of now. */
  onOpen: (id: string) => void;
}) {
  const [query, setQuery] = useState('');
  const [page, setPage] = useState<ChannelPage | null>(null);
  const [failed, setFailed] = useState('');
  const [creating, setCreating] = useState(false);
  const more = useAction();
  const joining = useAction();

  useEffect(() => {
    const stop = new AbortController();
    const timer = setTimeout(() => {
      client.findChannels(query, undefined, stop.signal).then(
        (found) => {
          setPage(found);
          setFailed('');
        },
        () => !stop.signal.aborted && setFailed('Nexus cannot be reached. Try again.'),
      );
    }, searchPause);
    return () => {
      clearTimeout(timer);
      stop.abort();
    };
  }, [client, query]);

  const open = (channel: FoundChannel) =>
    channel.joined
      ? onOpen(channel.id)
      : void joining.run(async () => onOpen(await client.joinChannel(channel.id)));

  if (creating) {
    return (
      <NewChannel
        client={client}
        connected={connected}
        onBack={() => setCreating(false)}
        onCreated={onOpen}
      />
    );
  }

  return (
    <div className="newchat">
      <div className="header">
        <span className="back">
          <IconButton label="Back to conversations" icon={<Icon name="back" />} onClick={onBack} />
        </span>
        <h2 className="chattitle">Channels</h2>
        {creates && (
          <span className="listactions">
            <IconButton
              label="New channel"
              icon={<Icon name="plus" />}
              onClick={() => setCreating(true)}
            />
          </span>
        )}
      </div>
      <TextField
        label="Find a channel"
        type="search"
        value={query}
        maxLength={channelNameLength}
        onChange={(event) => setQuery(event.target.value)}
      />
      <ErrorMessage>{failed || joining.problem}</ErrorMessage>
      {!page && !failed && <EmptyState>Loading…</EmptyState>}
      {page?.channels.length === 0 && (
        <EmptyState>{query.trim() ? 'No channel has this name.' : 'No channels yet.'}</EmptyState>
      )}
      {page && page.channels.length > 0 && (
        <PersonList label="Channels">
          {page.channels.map((channel) => (
            <PersonRow
              key={channel.id}
              title={`#${channel.name}`}
              subtitle={<ChannelLine channel={channel} />}
              avatar={<Avatar name={channel.name} toneKey={channel.id} size="compact" />}
              actions={
                <Button
                  variant={channel.joined ? 'secondary' : 'primary'}
                  disabled={!connected || joining.busy}
                  onClick={() => open(channel)}
                >
                  {channel.joined ? 'Open' : 'Join'}
                </Button>
              }
            />
          ))}
        </PersonList>
      )}
      {page?.next && (
        <Button
          disabled={more.busy}
          onClick={() =>
            void more.run(async () => {
              const next = await client.findChannels(query, page.next ?? undefined);
              setPage({ channels: [...page.channels, ...next.channels], next: next.next });
            })
          }
        >
          Show more
        </Button>
      )}
      <ErrorMessage>{more.problem}</ErrorMessage>
    </div>
  );
}

function ChannelLine({ channel }: { channel: FoundChannel }) {
  const { visibility, topic, archivedAt } = channel.channel;
  const members = channel.members === 1 ? '1 member' : `${channel.members} members`;
  return (
    <span className="channelline">
      {visibility === 'private' && <Tag>Private</Tag>}
      {archivedAt && <Tag>Archived</Tag>}
      {topic ? `${members} · ${topic}` : members}
    </span>
  );
}

function NewChannel({
  client,
  connected,
  onBack,
  onCreated,
}: {
  client: Client;
  connected: boolean;
  onBack: () => void;
  onCreated: (id: string) => void;
}) {
  const [name, setName] = useState('');
  const [topic, setTopic] = useState('');
  const [secret, setSecret] = useState(false);
  const creating = useAction();
  return (
    <form
      className="newchannel"
      aria-labelledby="new-channel"
      onSubmit={(event) => {
        event.preventDefault();
        void creating.run(async () =>
          onCreated(await client.createChannel(name, secret ? 'private' : 'public', topic)),
        );
      }}
    >
      <div className="header">
        <span className="back">
          <IconButton label="Back to channels" icon={<Icon name="back" />} onClick={onBack} />
        </span>
        <h2 className="chattitle" id="new-channel">
          New channel
        </h2>
      </div>
      <TextField
        label="Name"
        value={name}
        maxLength={channelNameLength}
        required
        onChange={(event) => setName(event.target.value)}
      />
      <TextField
        label="Topic (optional)"
        value={topic}
        maxLength={topicLength}
        onChange={(event) => setTopic(event.target.value)}
      />
      <label className="switchline">
        <Switch checked={secret} onChange={(event) => setSecret(event.target.checked)} />
        Private: only members find it
      </label>
      <ErrorMessage>{creating.problem}</ErrorMessage>
      <div className="actions start">
        <Button
          type="submit"
          variant="primary"
          disabled={!connected || creating.busy || name.trim().replace(/^#+/, '') === ''}
        >
          Create
        </Button>
        <Button onClick={onBack}>Cancel</Button>
      </div>
    </form>
  );
}
