import { useEffect, useState, type ReactNode } from 'react';
import { Button, ErrorMessage, IconButton } from '@meety-labs/ui';
import { isOver, type Call } from '../app';
import { Icon } from './icons';
import { againText, stateText, typeText } from './texts';
import type { CallAction, CallControls } from './useCallControls';

const actions: Record<CallAction, string> = {
  accept: 'Accept',
  decline: 'Decline',
  cancel: 'Cancel',
  'hang-up': 'End call',
};

function actionsFor(call: Call): CallAction[] {
  switch (call.state) {
    case 'connecting':
    case 'notified':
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

/** The notice before the time limit, in milliseconds. */
const noticeAhead = 5 * 60 * 1000;

/** Whether the call's time limit is near; changes by itself when it comes near. */
function useEndsSoon(call: Call) {
  const endsAt = call.state === 'ready' ? call.endsAt : null;
  // The time limit for which the notice is due; a new one waits again.
  const [dueFor, setDueFor] = useState<number | null>(null);
  useEffect(() => {
    if (endsAt === null) {
      return undefined;
    }

    const timer = setTimeout(
      () => setDueFor(endsAt),
      Math.max(0, endsAt - noticeAhead - performance.now()),
    );
    return () => clearTimeout(timer);
  }, [endsAt]);
  return endsAt !== null && dueFor === endsAt;
}

type Dock = 'top' | 'bottom';
const dockKey = 'nexus.callDock';

/** Where the floating card stays: kept for the next calls of this browser. */
function useDock(): [Dock, (dock: Dock) => void] {
  const [dock, setDock] = useState<Dock>(() => {
    try {
      return localStorage.getItem(dockKey) === 'top' ? 'top' : 'bottom';
    } catch {
      return 'bottom';
    }
  });
  const change = (next: Dock) => {
    setDock(next);
    try {
      localStorage.setItem(dockKey, next);
    } catch {
      // Kept for this page only.
    }
  };
  return [dock, change];
}

/**
 * A call: who, its state, and what can be done. Shows only what it is given. Floating, it can be
 * made small or moved to the top, so it does not cover the page; each call starts large.
 */
export function CallPanel({
  call,
  doubtful,
  connected,
  rings,
  floating,
  meeting,
  alsoElsewhere = false,
  meetingFull = false,
  joinsHere = false,
  onJoinHere,
  anotherDevice,
  controls: { busy, problemFor, act, again, close, silence },
}: {
  call: Call;
  /** Nobody knows whether it goes on. */
  doubtful: boolean;
  connected: boolean;
  /** It can be heard here. */
  rings: boolean;
  /** Above the page, because the page shows something else. */
  floating?: boolean;
  /** How to get into the ready meeting on this device; it depends on where the client runs. */
  meeting: ReactNode;
  /** The user is in the call on another device already. */
  alsoElsewhere?: boolean;
  /** No way in yet: the meeting is full. */
  meetingFull?: boolean;
  /** The user has asked to join here, though another device of theirs took the call. */
  joinsHere?: boolean;
  /** Joins here a call that another device of the user took; missing where that is not offered. */
  onJoinHere?: () => void;
  /** A personal link for another browser; missing where that is not offered. */
  anotherDevice?: ReactNode;
  controls: CallControls;
}) {
  const { id, state, otherUser } = call;
  const endsSoon = useEndsSoon(call);
  const [small, setSmall] = useState(false);
  const [dock, setDock] = useDock();
  // A new call starts large again.
  const [smallFor, setSmallFor] = useState(id);
  if (smallFor !== id) {
    setSmallFor(id);
    setSmall(false);
  }
  const status = (
    <p role="status" className="state">
      {doubtful && !connected ? 'No connection' : stateText(call)}
    </p>
  );
  const shownActions = (doubtful ? [] : actionsFor(call)).map((action) => (
    <Button
      key={action}
      variant={action === 'accept' ? 'primary' : 'danger'}
      disabled={busy}
      onClick={() => act(id, action)}
    >
      {actions[action]}
    </Button>
  ));
  const tools = floating && (
    <div className="calltools">
      <IconButton
        size="compact"
        label={dock === 'top' ? 'Move down' : 'Move up'}
        icon={<Icon name={dock === 'top' ? 'dockBottom' : 'dockTop'} />}
        onClick={() => setDock(dock === 'top' ? 'bottom' : 'top')}
      />
      <IconButton
        size="compact"
        label={small ? 'Expand' : 'Minimize'}
        aria-expanded={!small}
        icon={<Icon name={small ? 'expand' : 'minimize'} />}
        onClick={() => setSmall(!small)}
      />
    </div>
  );
  const classes = [
    'callpanel',
    floating && 'floating',
    floating && dock,
    floating && small && 'small',
  ]
    .filter(Boolean)
    .join(' ');

  if (floating && small) {
    return (
      <section className={classes} aria-label={typeText(call)}>
        <div className="callline">
          <span className="callwho">
            <strong>{otherUser.displayName}</strong>
            {status}
          </span>
          <div className="actions">{shownActions}</div>
          {tools}
        </div>
        <ErrorMessage>{problemFor(id)}</ErrorMessage>
      </section>
    );
  }

  return (
    <section className={classes} aria-label={typeText(call)}>
      <div className="callhead">
        <p className="eyebrow">{typeText(call)}</p>
        {tools}
      </div>
      <h2>{otherUser.displayName}</h2>
      {status}
      {state === 'ready' && (call.onThisDevice || joinsHere) && (
        <>
          {meeting}
          {alsoElsewhere && <p className="note">You are also in this call on another device.</p>}
          {meetingFull && <p className="note">The meeting is full. Waiting for a place.</p>}
          <p className="note">Ending the call ends the meeting.</p>
        </>
      )}
      {state === 'ready' && !call.onThisDevice && !joinsHere && onJoinHere && !doubtful && (
        <Button variant="primary" disabled={busy} onClick={onJoinHere}>
          Join here
        </Button>
      )}
      {state === 'ready' && !doubtful && anotherDevice}
      {endsSoon && <p className="note">The call ends in 5 minutes.</p>}
      <ErrorMessage>{problemFor(id)}</ErrorMessage>
      <div className="actions">
        {shownActions}
        {rings && <Button onClick={() => silence(id)}>Mute</Button>}
        {isOver(call) && (
          <>
            <Button variant="primary" disabled={busy || !connected} onClick={() => again(call)}>
              {againText(call)}
            </Button>
            <Button onClick={() => close(id)}>Close</Button>
          </>
        )}
      </div>
    </section>
  );
}
