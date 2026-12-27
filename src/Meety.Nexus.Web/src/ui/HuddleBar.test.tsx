import { act, fireEvent, render, screen } from '@testing-library/react';
import { ApiError, type ChatMessage, type Huddle, type Member, type TimelineState } from '../app';
import { TimelineView, type TimelineActions } from './Conversation';
import { HuddleBar } from './HuddleBar';
import { clockText } from './texts';

const expiresAt = '2026-12-27T15:04:00Z';
const until = `Valid until ${clockText(expiresAt)} while the huddle runs.`;

const person = (id: string, displayName: string) => ({
  id,
  loginName: id,
  displayName,
  picture: null,
  removed: false,
});

const members: Member[] = [
  { user: person('u1', 'Ada'), role: 'owner', joinedAt: '2026-12-25T10:00:00Z' },
  { user: person('u2', 'Bo'), role: 'member', joinedAt: '2026-12-25T10:00:00Z' },
];

const huddle: Huddle = {
  id: 'h1',
  state: 'running',
  startedBy: person('u2', 'Bo'),
  startedAt: '2026-12-25T10:00:00Z',
  endsAt: null,
  people: ['u2'],
  count: 1,
  guests: 0,
  youAreIn: false,
};

const bar = (change: Partial<Huddle> = {}, owner = false, onJoin = vi.fn(), onEnd = vi.fn()) =>
  render(
    <HuddleBar
      huddle={{ ...huddle, ...change }}
      members={members}
      owner={owner}
      connected
      onJoin={onJoin}
      onEnd={onEnd}
    />,
  );

test('a running huddle says how many are in it and lets the user join', () => {
  const onJoin = vi.fn();
  bar({}, false, onJoin);
  expect(screen.getByRole('status').textContent).toBe('Huddle · 1 person');
  fireEvent.click(screen.getByRole('button', { name: 'Join' }));
  expect(onJoin).toHaveBeenCalled();
  expect(screen.queryByRole('button', { name: 'End' })).toBeNull(); // Owners only.
});

test('a huddle that starts cannot be joined yet', () => {
  bar({ state: 'starting' }, true);
  expect(screen.getByRole('status').textContent).toBe('Huddle starting…');
  expect(screen.queryByRole('button')).toBeNull();
});

test('where this client cannot open it, the huddle is only shown', () => {
  render(
    <HuddleBar
      huddle={huddle}
      members={members}
      owner={false}
      connected
      onJoin={undefined}
      onEnd={vi.fn()}
    />,
  );
  expect(screen.queryByRole('button', { name: 'Join' })).toBeNull();
});

test('owners end it for everybody after asking', () => {
  const onEnd = vi.fn(() => Promise.resolve());
  bar({ youAreIn: true, count: 2, people: ['u1', 'u2'] }, true, vi.fn(), onEnd);
  expect(screen.getByRole('status').textContent).toBe('You are in the huddle · 2 people');
  fireEvent.click(screen.getByRole('button', { name: 'End' }));
  expect(onEnd).not.toHaveBeenCalled();
  fireEvent.click(screen.getByRole('button', { name: 'End for all' }));
  expect(onEnd).toHaveBeenCalled();
});

test('a notice comes five minutes before the time limit', () => {
  vi.useFakeTimers();
  try {
    vi.setSystemTime(new Date('2026-12-25T13:50:00Z'));
    bar({ endsAt: '2026-12-25T14:00:00Z' });
    expect(screen.queryByText('The huddle ends in a few minutes.')).toBeNull();
    act(() => vi.advanceTimersByTime(5 * 60_000));
    expect(screen.getByText('The huddle ends in a few minutes.')).toBeTruthy();
  } finally {
    vi.useRealTimers();
  }
});

test('a huddle that has ended is an entry in the history, without an author', () => {
  const entry = {
    id: 'm1',
    sequence: 1,
    author: null,
    kind: 'huddle',
    text: null,
    createdAt: '2026-12-25T10:42:00Z',
    editedAt: null,
    deletedAt: null,
    changedIn: 1,
    contentRevision: 1,
    threadId: null,
    replies: 0,
    lastReplyAt: null,
    reactions: [],
    mentions: [],
    huddle: {
      id: 'h1',
      startedAt: '2026-12-25T10:00:00Z',
      endedAt: '2026-12-25T10:42:00Z',
      people: 3,
      startedBy: person('u2', 'Bo'),
    },
  } as unknown as ChatMessage;
  const timeline: TimelineState = {
    messages: [entry],
    loaded: true,
    older: false,
    outbox: [],
    gone: false,
    typing: [],
    files: [],
    editFiles: [],
  };
  render(
    <TimelineView
      label="Team"
      header={null}
      timeline={timeline}
      me="u1"
      names={new Map()}
      connected
      placeholder="Message Team"
      actions={{ fileUrl: () => '', draft: { key: 'a', text: '' } } as unknown as TimelineActions}
    />,
  );
  expect(screen.getByText('Huddle · 42 min · 3 people')).toBeTruthy();
  expect(screen.queryByRole('button', { name: 'Add reaction' })).toBeNull();
});

test('guests count beside the members, and those in the huddle can invite and remove them', async () => {
  const guests = {
    copyLink: vi.fn(() => Promise.resolve({ shown: null, expiresAt })),
    withdrawLinks: vi.fn(() => Promise.resolve()),
    remove: vi.fn(() => Promise.resolve()),
  };
  render(
    <HuddleBar
      huddle={{ ...huddle, youAreIn: true, guests: 2 }}
      members={members}
      owner={false}
      connected
      onJoin={vi.fn()}
      onEnd={vi.fn()}
      guests={guests}
    />,
  );
  expect(screen.getAllByRole('status')[0]?.textContent).toBe(
    'You are in the huddle · 1 person · 2 guests',
  );
  fireEvent.click(screen.getByRole('button', { name: 'Guests' }));
  fireEvent.click(screen.getByRole('button', { name: 'Copy guest link' }));
  expect(await screen.findByText(`Guest link copied. ${until}`)).toBeTruthy(); // The server's time, not an hour.
  fireEvent.click(screen.getByRole('button', { name: 'Remove guests' }));
  expect(await screen.findByText('Guests removed.')).toBeTruthy();
  expect(guests.remove).toHaveBeenCalled();
});

test('a guest link that could not be copied is shown, and only to those in the huddle', async () => {
  const guests = {
    copyLink: () => Promise.resolve({ shown: 'https://nexus.example/#guest=t', expiresAt }),
    withdrawLinks: vi.fn(() => Promise.resolve()),
    remove: vi.fn(() => Promise.resolve()),
  };
  const { rerender } = render(
    <HuddleBar
      huddle={huddle}
      members={members}
      owner={false}
      connected
      onJoin={vi.fn()}
      onEnd={vi.fn()}
      guests={guests}
    />,
  );
  expect(screen.queryByRole('button', { name: 'Guests' })).toBeNull();
  rerender(
    <HuddleBar
      huddle={{ ...huddle, youAreIn: true }}
      members={members}
      owner={false}
      connected
      onJoin={vi.fn()}
      onEnd={vi.fn()}
      guests={guests}
    />,
  );
  fireEvent.click(screen.getByRole('button', { name: 'Guests' }));
  expect(screen.queryByRole('button', { name: 'Remove guests' })).toBeNull(); // No guests in it.
  fireEvent.click(screen.getByRole('button', { name: 'Copy guest link' }));
  expect(((await screen.findByLabelText('Guest link')) as HTMLInputElement).value).toBe(
    'https://nexus.example/#guest=t',
  );
});

test('removing guests that cannot be confirmed says so and can be tried again', async () => {
  const unconfirmed = new ApiError(503, 'urn:meety-nexus:guest-removal-unconfirmed');
  const guests = {
    copyLink: () => Promise.resolve({ shown: null, expiresAt }),
    withdrawLinks: vi.fn(() => Promise.resolve()),
    remove: vi.fn<() => Promise<void>>().mockRejectedValueOnce(unconfirmed).mockResolvedValue(),
  };
  const shown = (count: number) => (
    <HuddleBar
      huddle={{ ...huddle, youAreIn: true, guests: count }}
      members={members}
      owner={false}
      connected
      onJoin={vi.fn()}
      onEnd={vi.fn()}
      guests={guests}
    />
  );
  const { rerender } = render(shown(1));
  fireEvent.click(screen.getByRole('button', { name: 'Guests' }));
  fireEvent.click(screen.getByRole('button', { name: 'Remove guests' }));
  expect(await screen.findByText(/Not sure all guests left/)).toBeTruthy();
  expect(screen.queryByText('Guests removed.')).toBeNull();

  // The count went to zero meanwhile; trying again is still offered.
  rerender(shown(0));
  fireEvent.click(screen.getByRole('button', { name: 'Remove guests' }));
  expect(await screen.findByText('Guests removed.')).toBeTruthy();
  expect(guests.remove).toHaveBeenCalledTimes(2);
});
