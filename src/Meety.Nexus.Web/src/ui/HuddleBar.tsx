import { useEffect, useState } from 'react';
import { AvatarStack, Button, ErrorMessage, InlineConfirm } from '@meety-labs/ui';
import type { Huddle, Member } from '../app';
import { PersonAvatar } from './PersonAvatar';
import { peopleText } from './texts';
import { useAction } from './useAction';

/** Shown before the time limit of a huddle. */
const notice = 5 * 60_000;

/**
 * A running huddle of a group or channel, above the composer: who is in it, Join, and End for owners. A huddle
 * invites and never rings, so this is all there is of it on the page.
 */
export function HuddleBar({
  huddle,
  members,
  owner,
  connected,
  onJoin,
  onEnd,
}: {
  huddle: Huddle;
  members: readonly Member[];
  owner: boolean;
  connected: boolean;
  /** Missing where this client cannot open its meeting. Runs inside the click. */
  onJoin: (() => Promise<void>) | undefined;
  onEnd: () => Promise<void>;
}) {
  const [asking, setAsking] = useState(false);
  const ending = useAction();
  const joining = useAction();
  const endsSoon = useEndsSoon(huddle.endsAt);
  const people = huddle.people.flatMap(
    (id) => members.find(({ user }) => user.id === id)?.user ?? [],
  );
  const starting = huddle.state === 'starting';
  return (
    <section className="huddlebar" aria-label="Huddle">
      <div className="huddleline">
        {people.length > 0 && (
          <AvatarStack more={Math.max(0, huddle.count - people.length)}>
            {people.slice(0, 3).map((person) => (
              <PersonAvatar key={person.id} person={person} size="small" shape="round" />
            ))}
          </AvatarStack>
        )}
        <span className="huddlestate" role="status">
          {starting
            ? 'Huddle starting…'
            : huddle.youAreIn
              ? `You are in the huddle · ${peopleText(huddle.count)}`
              : `Huddle · ${peopleText(huddle.count)}`}
        </span>
        {onJoin && !starting && (
          <Button
            variant={huddle.youAreIn ? 'secondary' : 'primary'}
            disabled={joining.busy}
            onClick={() => void joining.run(onJoin)}
          >
            {huddle.youAreIn ? 'Join here' : 'Join'}
          </Button>
        )}
        {owner && !starting && (
          <Button hidden={asking} onClick={() => setAsking(true)}>
            End
          </Button>
        )}
      </div>
      {endsSoon && <p className="note">The huddle ends in a few minutes.</p>}
      {asking && (
        <InlineConfirm
          label="End huddle"
          confirmLabel="End for all"
          tone="danger"
          confirmDisabled={!connected || ending.busy}
          onConfirm={() =>
            void ending.run(async () => {
              await onEnd();
              setAsking(false);
            })
          }
          onCancel={() => setAsking(false)}
        >
          Everybody leaves the huddle.
        </InlineConfirm>
      )}
      <ErrorMessage>{ending.problem || joining.problem}</ErrorMessage>
    </section>
  );
}

/** Whether the time limit is less than five minutes away; it changes by itself when the time comes. */
function useEndsSoon(endsAt: string | null) {
  const [soonFor, setSoonFor] = useState<string | null>(null);
  useEffect(() => {
    if (!endsAt) return;
    const wait = Math.max(0, Date.parse(endsAt) - notice - Date.now());
    const timer = setTimeout(() => setSoonFor(endsAt), Math.min(wait, 2_147_483_647));
    return () => clearTimeout(timer);
  }, [endsAt]);
  return endsAt !== null && soonFor === endsAt;
}
