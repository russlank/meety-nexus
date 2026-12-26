import { ApiError, type Api, type Departure, type ElsewhereLink } from '../protocol';
import { pause } from './work';

/** What a page that becomes the meeting of a huddle does first: start one in a conversation (or find the one that
 * runs there), or join a huddle that runs. */
export type HuddleTarget = { start: string } | { join: string };

/** Ask again so often while a huddle is still starting or Meety is busy, then give up. */
const attempts = 5;
const between = 2_000;

const starting = 'urn:meety-nexus:huddle-starting';

/** Asking again can change the answer: the meeting is still being made, or Meety has no room for now. */
const passing = (error: unknown) =>
  error instanceof ApiError &&
  (error.type === starting || error.status === 503 || error.status === 0);

/**
 * The huddles of groups and channels. A huddle invites and never rings: its state comes with the conversations, and
 * the meeting runs on a page of its own, which this starts, joins and enters.
 */
export class Huddles {
  readonly #api: Api;

  constructor(api: Api) {
    this.#api = api;
  }

  /** Ends the huddle for everybody: owners of its conversation. */
  end = (id: string) => this.#api.endHuddle(id);

  /** A new link for guests: members in the huddle. */
  guestLink = (id: string) => this.#api.createGuestLink(id);

  withdrawGuestLinks = (id: string) => this.#api.withdrawGuestLinks(id);

  removeGuests = (id: string) => this.#api.removeGuests(id);

  /** A personal link to a huddle for another browser; show it on request only. */
  linkForAnotherDevice = (id: string, signal?: AbortSignal): Promise<ElsewhereLink> =>
    this.#api.joinHuddleElsewhere(id, signal);

  /** For the page that becomes the huddle: the link of this device to its meeting. A huddle that is still starting is
   * asked for again; other refusals are thrown, such as `huddle-over`. */
  async link(target: HuddleTarget, departure: Departure | undefined, signal: AbortSignal) {
    const id =
      'join' in target
        ? target.join
        : await this.#retried(signal, async () => {
            return (await this.#api.startHuddle(target.start)).id;
          });
    return this.#retried(
      signal,
      async () => (await this.#api.joinHuddle(id, departure, signal)).url,
    );
  }

  async #retried<T>(signal: AbortSignal, work: () => Promise<T>): Promise<T> {
    for (let attempt = 1; ; attempt++) {
      try {
        return await work();
      } catch (error) {
        if (!passing(error) || attempt === attempts || signal.aborted) {
          throw error;
        }
        await pause(Math.max(between, (error as ApiError).retryAfter), signal);
      }
    }
  }
}
