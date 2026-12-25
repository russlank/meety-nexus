import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { ApiError, type Api } from '../protocol';
import { Huddles } from './huddles';

const problem = (type: string, status = 409, retryAfter = 0) =>
  new ApiError(status, `urn:meety-nexus:${type}`, retryAfter);

const link = { url: 'https://meety.example/m/1', alsoElsewhere: false, expiresInSeconds: 900 };

function api(join: Api['joinHuddle'], start: Api['startHuddle'] = vi.fn()) {
  return { joinHuddle: vi.fn(join), startHuddle: vi.fn(start) } as unknown as Api & {
    joinHuddle: ReturnType<typeof vi.fn>;
    startHuddle: ReturnType<typeof vi.fn>;
  };
}

describe('huddles', () => {
  beforeEach(() => vi.useFakeTimers());
  afterEach(() => vi.useRealTimers());

  it('starts the huddle of a conversation, then joins it', async () => {
    const server = api(
      () => Promise.resolve(link),
      () => Promise.resolve({ id: 'h1' } as Awaited<ReturnType<Api['startHuddle']>>),
    );
    const url = await new Huddles(server).link(
      { start: 'c1' },
      'closeOrReturn',
      new AbortController().signal,
    );
    expect(url).toBe(link.url);
    expect(server.startHuddle).toHaveBeenCalledWith('c1');
    expect(server.joinHuddle).toHaveBeenCalledWith('h1', 'closeOrReturn', expect.anything());
  });

  it('asks again while the huddle is still starting', async () => {
    let asked = 0;
    const server = api(() =>
      ++asked < 3 ? Promise.reject(problem('huddle-starting')) : Promise.resolve(link),
    );
    const url = new Huddles(server).link({ join: 'h1' }, undefined, new AbortController().signal);
    await vi.advanceTimersByTimeAsync(5_000);
    await expect(url).resolves.toBe(link.url);
    expect(asked).toBe(3);
  });

  it('gives up on a huddle that is over, at once', async () => {
    const server = api(() => Promise.reject(problem('huddle-over')));
    await expect(
      new Huddles(server).link({ join: 'h1' }, undefined, new AbortController().signal),
    ).rejects.toMatchObject({ type: 'urn:meety-nexus:huddle-over' });
    expect(server.joinHuddle).toHaveBeenCalledTimes(1);
  });

  it('gives up after a few attempts while Meety is busy', async () => {
    const server = api(() => Promise.reject(problem('unavailable', 503)));
    const url = new Huddles(server).link({ join: 'h1' }, undefined, new AbortController().signal);
    const outcome = expect(url).rejects.toMatchObject({ status: 503 });
    await vi.advanceTimersByTimeAsync(20_000);
    await outcome;
    expect(server.joinHuddle).toHaveBeenCalledTimes(5);
  });
});
