import { useCallback, useState } from 'react';
import type { ChannelListAnswer, Session } from '../api';
import { nameLength, ownerNamed, stateText, topicLength } from './channelRules';
import { useAction, useLoaded } from './hooks';
import { Field, PageTitle, ProblemLine } from './parts';
import { timeText } from './texts';

export function Channels({ session }: { session: Session }) {
  const [text, setText] = useState('');
  const [search, setSearch] = useState('');
  const load = useCallback(
    (signal: AbortSignal) => session.requests.channels(search, undefined, signal),
    [session, search],
  );
  const { value, problem } = useLoaded(session, load);
  return (
    <main>
      <PageTitle>Channels</PageTitle>
      <p>Names and members only, never messages.</p>
      <form
        className="line"
        role="search"
        onSubmit={(event) => {
          event.preventDefault();
          setSearch(text.trim());
        }}
      >
        <Field
          label="Part of a name"
          type="search"
          value={text}
          onChange={(event) => setText(event.target.value)}
          maxLength={nameLength}
        />
        <button>Search</button>
      </form>
      <ProblemLine text={problem} />
      {value ? (
        <List key={search} session={session} search={search} first={value} />
      ) : (
        !problem && <p>Loading…</p>
      )}
      <NewChannel session={session} />
    </main>
  );
}

function List({
  session,
  search,
  first,
}: {
  session: Session;
  search: string;
  first: ChannelListAnswer;
}) {
  const [later, setLater] = useState<ChannelListAnswer>();
  const { busy, problem, run } = useAction(session);
  const channels = [...first.channels, ...(later?.channels ?? [])];
  const next = (later ?? first).next;
  if (channels.length === 0) {
    return <p>No channels found.</p>;
  }
  return (
    <section className="card">
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Visibility</th>
            <th>Members</th>
            <th>Last active</th>
            <th>State</th>
          </tr>
        </thead>
        <tbody>
          {channels.map((channel) => (
            <tr key={channel.id}>
              <td>
                <a href={`#/channels/${channel.id}`}>#{channel.name}</a>
              </td>
              <td>{channel.visibility === 'private' ? 'Private' : 'Public'}</td>
              <td>{channel.members}</td>
              <td>{timeText(channel.activeAt)}</td>
              <td>{stateText(channel)}</td>
            </tr>
          ))}
        </tbody>
      </table>
      <ProblemLine text={problem} />
      {next && (
        <button
          disabled={busy}
          onClick={() =>
            void run(async () => {
              const more = await session.requests.channels(search, next);
              setLater({
                channels: [...(later?.channels ?? []), ...more.channels],
                next: more.next,
              });
            })
          }
        >
          More
        </button>
      )}
    </section>
  );
}

function NewChannel({ session }: { session: Session }) {
  const [name, setName] = useState('');
  const [owner, setOwner] = useState('');
  const [topic, setTopic] = useState('');
  const [secret, setSecret] = useState(false);
  const [everybody, setEverybody] = useState(false);
  const { busy, problem, run } = useAction(session);
  return (
    <form
      className="card"
      aria-labelledby="new-channel"
      onSubmit={(event) => {
        event.preventDefault();
        void run(async () => {
          const user = await ownerNamed(session, owner);
          const channel = await session.requests.createChannel({
            name,
            owner: user.id,
            visibility: secret ? 'private' : 'public',
            topic,
            joinsNewUsers: everybody,
          });
          location.hash = `#/channels/${channel.id}`;
        });
      }}
    >
      <h2 id="new-channel">New channel</h2>
      <div className="fields">
        <Field
          label="Name"
          value={name}
          onChange={(event) => setName(event.target.value)}
          maxLength={nameLength}
          autoComplete="off"
          required
        />
        <Field
          label="Owner"
          hint="Login name"
          value={owner}
          onChange={(event) => setOwner(event.target.value)}
          autoComplete="off"
          autoCapitalize="none"
          required
        />
        <Field
          label="Topic (optional)"
          value={topic}
          onChange={(event) => setTopic(event.target.value)}
          maxLength={topicLength}
          autoComplete="off"
        />
      </div>
      <div className="checks">
        <label className="check">
          <input
            type="checkbox"
            checked={secret}
            onChange={(event) => setSecret(event.target.checked)}
          />
          Private: only members find it
        </label>
        <label className="check">
          <input
            type="checkbox"
            checked={everybody}
            onChange={(event) => setEverybody(event.target.checked)}
          />
          New users join it
        </label>
      </div>
      <ProblemLine text={problem} />
      <div className="actions">
        <button className="main" disabled={busy}>
          Create
        </button>
      </div>
    </form>
  );
}
