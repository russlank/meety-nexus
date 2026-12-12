import { useEffect } from 'react';
import { isOver, type Call, type Client } from '../app';
import { Icon } from './icons';
import { againText, stateText, typeText } from './texts';
import { useAction } from './useAction';

const actions = { accept: 'Accept', decline: 'Decline', cancel: 'Cancel', 'hang-up': 'Hang up' };

function actionsFor(call: Call): (keyof typeof actions)[] {
  switch (call.state) {
    case 'connecting':
    case 'ringing':
      return call.role === 'caller' ? ['cancel'] : ['accept', 'decline'];
    case 'provisioning':
      return [call.role === 'caller' ? 'cancel' : 'hang-up'];
    case 'ready':
      return ['hang-up'];
    default:
      return [];
  }
}

export function CallCard({
  client,
  call,
  doubtful,
  link,
  connected,
  rings,
  floating,
}: {
  client: Client;
  call: Call;
  /** Nobody knows whether it goes on. */
  doubtful: boolean;
  link: string | null;
  connected: boolean;
  /** It can be heard in this browser. */
  rings: boolean;
  /** Above the page, because the page shows something else. */
  floating?: boolean;
}) {
  const { busy, problem, run } = useAction();
  const { id, state, role, type, otherUser } = call;

  // The card is on the page now; that is what the report says.
  const incoming = role === 'recipient' && state === 'connecting' && !doubtful;
  useEffect(() => (incoming ? client.present(id) : undefined), [client, id, incoming]);

  return (
    <section className={floating ? 'callpanel floating' : 'callpanel'} aria-label={typeText(call)}>
      <p className="eyebrow">{typeText(call)}</p>
      <h2>{otherUser.displayName}</h2>
      <p role="status" className="state">
        {doubtful && !connected ? 'No connection' : stateText(call)}
      </p>
      {state === 'ready' && call.onThisDevice && (
        <>
          {link ? (
            <a className="primary" href={link} target="_blank" rel="noopener noreferrer">
              <Icon name="external" />
              Open meeting
            </a>
          ) : (
            <p>Getting the link…</p>
          )}
          <p className="note">The meeting stays open when you hang up here.</p>
        </>
      )}
      <p className="problem" role="alert">
        {problem}
      </p>
      <div className="actions">
        {(doubtful ? [] : actionsFor(call)).map((action) => (
          <button
            key={action}
            className={action === 'accept' ? 'primary' : 'danger'}
            disabled={busy}
            onClick={() => void run(() => client.act(id, action))}
          >
            {actions[action]}
          </button>
        ))}
        {rings && (
          <button className="secondary" onClick={() => client.silence(id)}>
            Mute
          </button>
        )}
        {isOver(call) && (
          <>
            <button
              className="primary"
              disabled={busy || !connected}
              onClick={() => void run(() => client.call(otherUser.id, type))}
            >
              {againText(call)}
            </button>
            <button className="secondary" onClick={() => client.close(id)}>
              Close
            </button>
          </>
        )}
      </div>
    </section>
  );
}
