/**
 * What the user has written but not sent, per conversation and per thread, so that it waits there
 * while they look elsewhere. In memory only: it goes with the page, and with the signed-in user.
 */
export class Drafts {
  readonly #texts = new Map<string, string>();

  /** The key of a conversation (`thread` null) or of a thread in it. */
  static key(conversation: string, thread: string | null) {
    return thread === null ? conversation : `${conversation}/${thread}`;
  }

  text(key: string) {
    return this.#texts.get(key) ?? '';
  }

  keep(key: string, text: string) {
    if (text.trim() === '') this.#texts.delete(key);
    else this.#texts.set(key, text);
  }

  forget() {
    this.#texts.clear();
  }
}
