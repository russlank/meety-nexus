import { useCallback, useState } from 'react';
import type { ChannelInfo, Session } from '../api';
import { nameLength, ownerNamed, stateText, topicLength } from './channelRules';
import { useAction, useLoaded } from './hooks';
import { Careful, Field, PageTitle, ProblemLine } from './parts';
import { timeText } from './texts';
import { NewWebhook } from './Webhooks';

export function Channel({ session, id }: { session: Session; id: string }) {
  const load = useCallback(
    (signal: AbortSignal) => session.requests.channel(id, signal),
    [session, id],
  );
  const { value, problem, reload } = useLoaded(session, load);
  return (
    <main>
      <p>
        <a href="#/channels">All channels</a>
      </p>
      <ProblemLine text={problem} />
      {value && (
        <>
          <PageTitle>#{value.name}</PageTitle>
          <p>
            {value.visibility === 'private' ? 'Private' : 'Public'}, {value.members}{' '}
            {value.members === 1 ? 'member' : 'members'}, {value.owners}{' '}
            {value.owners === 1 ? 'owner' : 'owners'}. Created {timeText(value.createdAt)}, last
            active {timeText(value.activeAt)}. {stateText(value)}
          </p>
          <Settings
            key={`${value.name}/${value.topic ?? ''}/${value.joinsNewUsers}`}
            session={session}
            channel={value}
            changed={reload}
          />
          <Owner session={session} channel={value} changed={reload} />
          {value.archivedAt === null && <NewWebhook session={session} channel={value.id} />}
          <State session={session} channel={value} changed={reload} />
        </>
      )}
      {!value && !problem && <p>Loading…</p>}
    </main>
  );
}

interface Part {
  session: Session;
  channel: ChannelInfo;
  changed: () => void;
}

function Settings({ session, channel, changed }: Part) {
  const [name, setName] = useState(channel.name);
  const [topic, setTopic] = useState(channel.topic ?? '');
  const [everybody, setEverybody] = useState(channel.joinsNewUsers);
  const { busy, problem, run } = useAction(session);
  const same =
    name === channel.name && topic === (channel.topic ?? '') && everybody === channel.joinsNewUsers;
  return (
    <form
      className="card"
      aria-label="Name and topic"
      onSubmit={(event) => {
        event.preventDefault();
        void run(async () => {
          await session.requests.changeChannel(channel.id, {
            name,
            topic,
            joinsNewUsers: everybody,
          });
          changed();
        });
      }}
    >
      <div className="line">
        <Field
          label="Name"
          value={name}
          onChange={(event) => setName(event.target.value)}
          maxLength={nameLength}
          autoComplete="off"
          required
        />
        <Field
          label="Topic"
          value={topic}
          onChange={(event) => setTopic(event.target.value)}
          maxLength={topicLength}
          autoComplete="off"
        />
      </div>
      <label className="check">
        <input
          type="checkbox"
          checked={everybody}
          onChange={(event) => setEverybody(event.target.checked)}
        />
        New users join it
      </label>
      <button disabled={busy || same}>Save</button>
      <ProblemLine text={problem} />
    </form>
  );
}

/** Somebody to run it, for example after the owners left. */
function Owner({ session, channel, changed }: Part) {
  const [login, setLogin] = useState('');
  const { busy, problem, run } = useAction(session);
  return (
    <form
      className="card"
      aria-labelledby="owner"
      onSubmit={(event) => {
        event.preventDefault();
        void run(async () => {
          const user = await ownerNamed(session, login);
          await session.requests.makeChannelOwner(channel.id, user.id);
          setLogin('');
          changed();
        });
      }}
    >
      <h2 id="owner">Make owner</h2>
      <div className="line labelled">
        <Field
          label="Login name"
          hint="Joins the channel if not a member."
          value={login}
          onChange={(event) => setLogin(event.target.value)}
          autoComplete="off"
          autoCapitalize="none"
          required
        />
        <button disabled={busy}>Make owner</button>
      </div>
      <ProblemLine text={problem} />
    </form>
  );
}

function State({ session, channel, changed }: Part) {
  const { busy, problem, run } = useAction(session);
  const archived = channel.archivedAt !== null;
  return (
    <section className="card" aria-label="Archive or delete">
      <div className="actions">
        <button
          disabled={busy}
          onClick={() =>
            void run(() =>
              session.requests.changeChannel(channel.id, { archived: !archived }).then(changed),
            )
          }
        >
          {archived ? 'Restore' : 'Archive'}
        </button>
        <Careful
          label="Delete"
          effect={`#${channel.name} is deleted with all its messages and files, for everybody. This cannot be undone; archiving keeps them.`}
          session={session}
          work={async () => {
            await session.requests.deleteChannel(channel.id);
            location.hash = '#/channels';
          }}
        />
      </div>
      <small>Archived channels can be read, not written in.</small>
      <ProblemLine text={problem} />
    </section>
  );
}
