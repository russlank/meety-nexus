import { useCallback } from 'react';
import type { HuddleInfo, Session } from '../api';
import { useAction, useLoaded } from './hooks';
import { PageTitle, ProblemLine } from './parts';
import { timeText } from './texts';

/** Running huddles of groups and channels: where and how many, never who. */
export function Huddles({ session }: { session: Session }) {
  const load = useCallback((signal: AbortSignal) => session.requests.huddles(signal), [session]);
  const { value, problem, reload } = useLoaded(session, load);
  const action = useAction(session);
  return (
    <main>
      <PageTitle>Huddles</PageTitle>
      <p>Meetings that run in groups and channels now.</p>
      <ProblemLine text={problem} />
      {!value ? (
        !problem && <p>Loading…</p>
      ) : value.huddles.length === 0 ? (
        <p>No huddles.</p>
      ) : (
        <section className="card">
          <table>
            <thead>
              <tr>
                <th>Where</th>
                <th>Since</th>
                <th>People</th>
                <th>Guests</th>
                <th />
              </tr>
            </thead>
            <tbody>
              {value.huddles.map((huddle) => (
                <tr key={huddle.id}>
                  <td>
                    <Where huddle={huddle} />
                  </td>
                  <td>{huddle.state === 'starting' ? 'Starting' : timeText(huddle.startedAt)}</td>
                  <td>{huddle.people}</td>
                  <td>{huddle.guests}</td>
                  <td>
                    <button
                      disabled={action.busy}
                      onClick={() =>
                        void action.run(() => session.requests.endHuddle(huddle.id).then(reload))
                      }
                    >
                      End
                    </button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          <small>Ending disconnects everybody in it.</small>
          <ProblemLine text={action.problem} />
        </section>
      )}
      <button onClick={reload}>Refresh</button>
    </main>
  );
}

function Where({ huddle }: { huddle: HuddleInfo }) {
  if (huddle.kind === 'channel') {
    return <a href={`#/channels/${huddle.conversationId}`}>#{huddle.conversationName}</a>;
  }
  return <>{huddle.conversationName ? `${huddle.conversationName} (group)` : 'A group'}</>;
}
