import { useEffect, useState } from 'react';
import type { Client, HistoryState, PastCall } from '../app';
import { Avatar } from './Avatar';
import { Icon } from './icons';
import { outcomeText, whenText } from './texts';
import { useAction } from './useAction';

export function History({
  client,
  history: { missedOnly, calls, more, fresh, unseen },
  free,
  connected,
}: {
  client: Client;
  history: HistoryState;
  /** New calls are possible. */
  free: boolean;
  connected: boolean;
}) {
  const { busy, problem, run } = useAction();
  // The question is about the calls that were on the screen then. If others appear, it goes away.
  const [asked, setAsked] = useState<readonly PastCall[] | null>(null);
  const asking = calls !== null && asked === calls;
  useEffect(() => client.lookAtHistory(), [client]);

  return (
    <section className="page" aria-labelledby="history">
      <h2 className="title" id="history">
        Call history
      </h2>
      <div className="filters">
        {[false, true].map((missed) => (
          <button
            key={String(missed)}
            className="pill"
            aria-pressed={missed === missedOnly}
            onClick={() => client.filterHistory(missed)}
          >
            {missed ? 'Missed' : 'All calls'}
            {missed && unseen > 0 && <span className="count">{unseen}</span>}
          </button>
        ))}
      </div>
      <p className="problem" role="alert">
        {problem}
      </p>
      {!calls && <p className="empty">Loading…</p>}
      {calls?.length === 0 && (
        <p className="empty">{missedOnly ? 'No missed calls' : 'No calls yet'}</p>
      )}
      <ul className="history">
        {calls?.map((call) => {
          const { id, type, otherUser, startedAt } = call;
          const name = otherUser?.displayName ?? 'Removed user';
          return (
            <li key={id} className="historyrow">
              <Avatar id={otherUser?.id ?? id} name={name} />
              <span className="info">
                <span className="name">
                  {name} {fresh.has(id) && <strong className="new">New</strong>}
                </span>
                <span className="meta">
                  <span className={call.missed ? 'missed' : undefined}>{outcomeText(call)}</span>
                  {` · ${type === 'video' ? 'Video' : 'Audio'} · `}
                  <time dateTime={startedAt}>{whenText(startedAt)}</time>
                </span>
              </span>
              {otherUser &&
                call.canCall &&
                (['audio', 'video'] as const).map((kind) => (
                  <button
                    key={kind}
                    className="icon"
                    disabled={busy || !free}
                    aria-label={`${kind === 'audio' ? 'Audio' : 'Video'} call to ${name}`}
                    title={`${kind === 'audio' ? 'Audio' : 'Video'} call`}
                    onClick={() => void run(() => client.call(otherUser.id, kind))}
                  >
                    <Icon name={kind} />
                  </button>
                ))}
            </li>
          );
        })}
      </ul>
      <div className="actions start">
        {more && (
          <button
            className="secondary"
            disabled={busy || !connected}
            onClick={() => void run(client.olderCalls)}
          >
            Show older
          </button>
        )}
        {calls && calls.length > 0 && !asking && (
          <button
            className="secondary"
            disabled={busy || !connected}
            onClick={() => setAsked(calls)}
          >
            Clear history
          </button>
        )}
      </div>
      {calls && calls.length > 0 && asking && (
        <div className="confirm" role="group" aria-label="Clear history">
          <p>Clear all your calls, on all your devices?</p>
          <div className="actions start">
            <button
              className="danger"
              disabled={busy || !connected}
              onClick={() => {
                setAsked(null);
                void run(client.clearHistory);
              }}
            >
              Clear
            </button>
            <button className="secondary" onClick={() => setAsked(null)}>
              Keep
            </button>
          </div>
        </div>
      )}
    </section>
  );
}
