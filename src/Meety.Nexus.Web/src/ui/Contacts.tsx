import { useEffect, useRef, useState, type ReactNode } from 'react';
import type { CallType, Client, Contact, PastCall, Person } from '../app';
import { Avatar } from './Avatar';
import { Icon } from './icons';
import { outcomeText, problemText, whenText } from './texts';
import { useAction } from './useAction';

const shortest = 2;
const typingPause = 250;
const recentCalls = 3;

/** Somebody in the list. Found people may not be callable. */
export type Shown = Pick<Person, 'id' | 'displayName'> &
  Partial<Pick<Person, 'loginName'>> & { canCall?: boolean };

const callTypes = ['audio', 'video'] as const;
const typeName = (type: CallType) => (type === 'audio' ? 'Audio' : 'Video');

/** Finds people, and shows those whom the user has saved while nobody is searched. */
export function ContactList({
  client,
  contacts,
  selected,
  select,
  free,
}: {
  client: Client;
  contacts: readonly Contact[] | null;
  selected: string | null;
  select: (person: Shown) => void;
  /** New calls are possible. */
  free: boolean;
}) {
  const [text, setText] = useState('');
  const [found, setFound] = useState<{ people: Person[]; problem: string } | null>(null);
  const { busy, problem, run } = useAction();
  const search = useRef<HTMLInputElement>(null);
  const wanted = text.trim();
  useEffect(() => client.watchContacts(), [client]);

  useEffect(() => {
    const jump = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault();
        search.current?.focus();
      }
    };
    document.addEventListener('keydown', jump);
    return () => document.removeEventListener('keydown', jump);
  }, []);

  useEffect(() => {
    if (wanted.length < shortest) {
      return;
    }
    const stop = new AbortController();
    const show = (result: { people: Person[]; problem: string }) => {
      if (!stop.signal.aborted) {
        setFound(result);
      }
    };
    const timer = setTimeout(() => {
      client.search(wanted, stop.signal).then(
        (people) => show({ people, problem: '' }),
        (error: unknown) => show({ people: [], problem: problemText(error) }),
      );
    }, typingPause);
    return () => {
      clearTimeout(timer);
      stop.abort();
    };
  }, [client, wanted]);

  const searching = wanted.length >= shortest;
  const result = searching ? found : null;
  const shown: readonly Shown[] = searching ? (result?.people ?? []) : (contacts ?? []);
  const count = `${shown.length} ${shown.length === 1 ? 'person' : 'people'}`;
  return (
    <section className="listpane" aria-labelledby="people">
      <p className="eyebrow">Personal workspace</p>
      <h2 className="title" id="people">
        Contacts
      </h2>
      <label className="search">
        <Icon name="search" />
        <input
          ref={search}
          type="search"
          placeholder="Find people…"
          aria-label="Find people"
          value={text}
          onChange={(event) => setText(event.target.value)}
        />
        <kbd>Ctrl K</kbd>
      </label>
      <div className="section">
        <span>{searching ? 'Found' : 'Saved contacts'}</span>
        {(searching ? result : contacts) && <small>{count}</small>}
      </div>
      <p className="problem" role="alert">
        {problem || result?.problem}
      </p>
      {result && !result.problem && shown.length === 0 && <p className="empty">Nobody found</p>}
      {!searching && contacts?.length === 0 && (
        <p className="empty">Find people and save them with the star.</p>
      )}
      <ul className="people">
        {shown.map((person) => {
          const { id, displayName, loginName, canCall = true } = person;
          return (
            <li key={id} className={id === selected ? 'person selected' : 'person'}>
              <button
                className="pick"
                aria-label={displayName}
                aria-current={id === selected ? 'true' : undefined}
                onClick={() => select(person)}
              >
                <Avatar id={id} name={displayName} />
                <span className="info">
                  <span className="name">{displayName}</span>
                  {loginName && <span className="meta">@{loginName}</span>}
                </span>
              </button>
              {canCall &&
                callTypes.map((type) => (
                  <button
                    key={type}
                    className="icon"
                    disabled={busy || !free}
                    aria-label={`${typeName(type)} call to ${displayName}`}
                    title={`${typeName(type)} call`}
                    onClick={() => void run(() => client.call(id, type))}
                  >
                    <Icon name={type} />
                  </button>
                ))}
            </li>
          );
        })}
      </ul>
      <hr />
      <p className="note">
        <Icon name="info" />
        Search by name or login name.
      </p>
    </section>
  );
}

/** One person: saving, calling, and the last calls with them. A present call takes the place of the
 * buttons. */
export function ContactDetail({
  client,
  person,
  contacts,
  calls,
  free,
  connected,
  call,
  back,
}: {
  client: Client;
  person: Shown | null;
  contacts: readonly Contact[] | null;
  calls: readonly PastCall[] | null;
  free: boolean;
  connected: boolean;
  /** The present call with this person, if it is shown here. */
  call: ReactNode;
  /** Back to the list, where both do not fit beside each other. */
  back: () => void;
}) {
  const { busy, problem, run } = useAction();
  if (!person) {
    return (
      <aside className="detail" aria-label="Contact details">
        <p className="empty">Choose a person to call.</p>
      </aside>
    );
  }
  const { id, displayName, canCall = true } = person;
  const saved = contacts?.find((contact) => contact.id === id);
  const loginName = person.loginName ?? saved?.loginName;
  const recent = (calls ?? []).filter((past) => past.otherUser?.id === id).slice(0, recentCalls);
  return (
    <aside className="detail" aria-label="Contact details">
      <div className="header">
        <button className="icon back" aria-label="Back to contacts" onClick={back}>
          <Icon name="back" />
        </button>
        <span className="eyebrow">Contact details</span>
        <button
          className={saved ? 'icon star saved' : 'icon star'}
          disabled={busy || !connected || !contacts}
          aria-label={`${displayName} in my list`}
          aria-pressed={!!saved}
          title={saved ? 'Saved' : 'Save'}
          onClick={() => void run(() => (saved ? client.removeContact(id) : client.addContact(id)))}
        >
          <Icon name="star" />
        </button>
      </div>
      <div className="hero">
        <Avatar id={id} name={displayName} large />
        {/* With a call, the call names the person. */}
        {call ? <p className="heroname">{displayName}</p> : <h2>{displayName}</h2>}
        {loginName && <p>@{loginName}</p>}
      </div>
      <p className="problem" role="alert">
        {problem}
      </p>
      {call ??
        (canCall && (
          <>
            <div className="actions">
              {callTypes.map((type) => (
                <button
                  key={type}
                  className={type === 'video' ? 'primary' : 'secondary'}
                  disabled={busy || !free}
                  onClick={() => void run(() => client.call(id, type))}
                >
                  <Icon name={type} />
                  {`${typeName(type)} call`}
                </button>
              ))}
            </div>
            <p className="note">
              <Icon name="external" />
              The meeting opens in its own tab.
            </p>
          </>
        ))}
      <div className="activity">
        <h3>Recent calls</h3>
        {recent.length === 0 && <p className="small">No calls yet</p>}
        <ul>
          {recent.map((past) => (
            <li key={past.id} className="entry">
              <span className={past.missed ? 'eventicon missed' : 'eventicon'}>
                <Icon
                  name={past.missed ? 'missed' : past.role === 'caller' ? 'outgoing' : 'incoming'}
                />
              </span>
              <span className="grow">
                <span className="name">{outcomeText(past)}</span>
                <span className="meta">{typeName(past.type)}</span>
              </span>
              <time className="time" dateTime={past.startedAt}>
                {whenText(past.startedAt)}
              </time>
            </li>
          ))}
        </ul>
      </div>
    </aside>
  );
}
