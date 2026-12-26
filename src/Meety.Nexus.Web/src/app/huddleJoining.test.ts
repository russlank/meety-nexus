import { Api } from '../protocol';
import { FakeServer, settle } from '../test/fakeServer';
import { fakePlatform } from '../test/platform';
import type { HuddleTarget } from './huddles';
import { Client } from './client';
import type { Platform } from './platform';

const alice = { id: 'a', loginName: 'alice', displayName: 'Alice', picture: null };
const signedIn = { device: { id: 'd', name: 'Test' }, user: alice };
const link = { url: 'https://meet.test/join#secret', alsoElsewhere: false, expiresInSeconds: 900 };
const huddle = {
  id: 'h1',
  state: 'running',
  startedBy: alice,
  startedAt: '2026-12-25T10:00:00Z',
  endsAt: null,
  people: [],
  count: 0,
  guests: 0,
  youAreIn: false,
};

let server: FakeServer;
let pages: string[];
let stop: () => void;

function open(platform: Partial<Platform>) {
  server = new FakeServer();
  pages = [];
  const client = new Client(
    new Api({ fetch: server.fetch }),
    fakePlatform({
      enter: (address) => pages.push(address),
      leave: () => pages.push('left'),
      ...platform,
    }),
    () => 0.5,
  );
  stop = client.start();
  return client;
}

beforeEach(() => vi.useFakeTimers());
afterEach(() => {
  stop();
  vi.useRealTimers();
});

test('the page of a huddle starts it, joins it and becomes its meeting, with nothing else', async () => {
  const client = open({ becomesMeeting: true, huddlePage: { start: 'c1' } });
  expect(await server.answer(signedIn)).toBe('/me');
  expect(await server.answer(huddle, 201)).toBe('/conversations/c1/huddle');
  expect(await server.answer(link)).toBe('/huddles/h1/join');
  expect(pages).toEqual([link.url]);
  expect(server.streams).toHaveLength(0); // No event stream: this page only becomes the meeting.
  expect(client.getState().huddleRefused).toBeNull();
});

test('the page of a huddle that is over says so and closes on request', async () => {
  const client = open({ becomesMeeting: true, huddlePage: { join: 'h1' } });
  await server.answer(signedIn);
  expect(await server.answer({ type: 'urn:meety-nexus:huddle-over' }, 409)).toBe(
    '/huddles/h1/join',
  );
  expect(client.getState().huddleRefused).toBe('urn:meety-nexus:huddle-over');
  client.closeHuddlePage();
  expect(pages).toEqual(['left']);
});

test('a browser opens a page of its own for the huddle and asks nothing itself', async () => {
  const opened: HuddleTarget[] = [];
  const client = open({ openHuddlePage: (target) => (opened.push(target), () => undefined) });
  await server.answer(signedIn);
  await client.joinHuddle('h1');
  expect(opened).toEqual([{ join: 'h1' }]);
  expect(server.requests.map(({ path }) => path)).not.toContain('/huddles/h1/join');
});

test('a program that opens meetings from the answers has the link asked for here', async () => {
  const said: string[] = [];
  const client = open({
    joinsHuddlesHere: true,
    openHuddlePage: () => (said.push('expect'), () => said.push('cancel')),
  });
  await server.answer(signedIn);
  const joined = client.joinHuddle('h1');
  await settle();
  const request = server.requests.find(({ path }) => path === '/huddles/h1/join');
  expect(request).toBeDefined();
  request?.answer(200, link);
  await joined;
  expect(said).toEqual(['expect']);

  const refused = client.joinHuddle('h2');
  await settle();
  server.requests
    .find(({ path }) => path === '/huddles/h2/join')
    ?.answer(409, { type: 'urn:meety-nexus:huddle-over' });
  await expect(refused).rejects.toMatchObject({ type: 'urn:meety-nexus:huddle-over' });
  expect(said).toEqual(['expect', 'expect', 'cancel']); // Nothing comes: the program stops waiting.
});
