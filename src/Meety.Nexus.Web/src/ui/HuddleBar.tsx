import { useEffect, useState } from 'react';
import { AvatarStack, Button, ErrorMessage, InlineConfirm } from '@meety-labs/ui';
import type { Huddle, Member } from '../app';
import { PersonAvatar } from './PersonAvatar';
import { clockText, huddlePeopleText } from './texts';
import { useAction } from './useAction';

/** Shown before the time limit of a huddle. */
const notice = 5 * 60_000;

/** What members in a huddle can do about guests; missing where the server lets no guests in. */
export interface GuestActions {
  /** Makes a new link and copies it: `shown` is the link when it could not be copied. */
  copyLink: () => Promise<{ shown: string | null; expiresAt: string }>;
  withdrawLinks: () => Promise<void>;
  remove: () => Promise<void>;
}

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
  guests,
}: {
  huddle: Huddle;
  members: readonly Member[];
  owner: boolean;
  connected: boolean;
  /** Missing where this client cannot open its meeting. Runs inside the click. */
  onJoin: (() => Promise<void>) | undefined;
  onEnd: () => Promise<void>;
  guests?: GuestActions;
}) {
  const [asking, setAsking] = useState(false);
  const [guestsOpen, setGuestsOpen] = useState(false);
  const ending = useAction();
  const joining = useAction();
  const endsSoon = useEndsSoon(huddle.endsAt);
  const people = huddle.people.flatMap(
    (id) => members.find(({ user }) => user.id === id)?.user ?? [],
  );
  const starting = huddle.state === 'starting';
  const withGuests = !!guests && huddle.youAreIn && !starting;
  return (
    <section className="huddlebar" aria-label="Huddle">
      {/* Who and the buttons each keep together: on a phone the buttons go below as one row. */}
      <div className="huddleline">
        <span className="huddlewho">
          {people.length > 0 && (
            <AvatarStack more={Math.max(0, huddle.count - people.length)}>
              {people.slice(0, 3).map((person) => (
                <PersonAvatar key={person.id} person={person} size="small" stacked />
              ))}
            </AvatarStack>
          )}
          <span className="huddlestate" role="status">
            {starting
              ? 'Huddle starting…'
              : huddle.youAreIn
                ? `You are in the huddle · ${huddlePeopleText(huddle.count, huddle.guests)}`
                : `Huddle · ${huddlePeopleText(huddle.count, huddle.guests)}`}
          </span>
        </span>
        <span className="huddleactions">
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
          {withGuests && (
            <Button aria-expanded={guestsOpen} onClick={() => setGuestsOpen((open) => !open)}>
              Guests
            </Button>
          )}
        </span>
      </div>
      {withGuests && guestsOpen && <Guests actions={guests} count={huddle.guests} />}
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

/** Copy a guest link, withdraw the links, remove the guests. */
function Guests({ actions, count }: { actions: GuestActions; count: number }) {
  const working = useAction();
  const [note, setNote] = useState('');
  const [shown, setShown] = useState<string | null>(null);
  // Removing failed: offered again even if no guest is counted any more.
  const [unsure, setUnsure] = useState(false);
  const done = (text: string) => {
    setNote(text);
    setShown(null);
  };
  return (
    <>
      <div className="huddleguests" role="group" aria-label="Guests">
        <Button
          disabled={working.busy}
          onClick={() =>
            void working.run(async () => {
              const { shown: link, expiresAt } = await actions.copyLink();
              setShown(link);
              const until = `Valid until ${clockText(expiresAt)} while the huddle runs.`;
              setNote(link ? `Copy the link. ${until}` : `Guest link copied. ${until}`);
            })
          }
        >
          Copy guest link
        </Button>
        <Button
          disabled={working.busy}
          onClick={() =>
            void working.run(async () => {
              await actions.withdrawLinks();
              done('Guest links withdrawn.');
            })
          }
        >
          Withdraw links
        </Button>
        {(count > 0 || unsure) && (
          <Button
            disabled={working.busy}
            onClick={() =>
              void working.run(async () => {
                try {
                  await actions.remove();
                } catch (error) {
                  setUnsure(true);
                  done('');
                  throw error;
                }
                setUnsure(false);
                done('Guests removed.');
              })
            }
          >
            Remove guests
          </Button>
        )}
      </div>
      {shown && <input className="guestlink" readOnly value={shown} aria-label="Guest link" />}
      {note && (
        <p className="note" role="status">
          {note}
        </p>
      )}
      <ErrorMessage>{working.problem}</ErrorMessage>
    </>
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
