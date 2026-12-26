import type { Api } from '../protocol';

/** What a guest page needs: where the link leads, and the way in. */
export interface GuestEntry {
  /** The channel's name with `#`, the group's name, or `null`. */
  title(signal: AbortSignal): Promise<string | null>;
  /** Meety's page for the guest, to open at once. */
  admit(name: string): Promise<string>;
}

/** The way in for a guest link, without an account. */
export const guestEntry = (
  api: Pick<Api, 'guestLink' | 'admitGuest'>,
  token: string,
): GuestEntry => ({
  title: async (signal) => (await api.guestLink(token, signal)).title,
  admit: async (name) => (await api.admitGuest(token, name.trim())).link,
});
