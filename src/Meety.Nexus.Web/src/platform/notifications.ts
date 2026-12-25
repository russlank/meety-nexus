import type { Notifications, ShownCall, ShownHuddle, ShownMessages } from '../app';

/** Browsers offer them only with HTTPS or on `localhost`. Those on Android have the interface, but
 * refuse it to a page without a service worker. */
const possible =
  window.isSecureContext && 'Notification' in window && !navigator.userAgent.includes('Android');

/** Android shows notifications only through a service worker: that of Web Push (push.ts) shows those of messages for a
 * page that is out of sight, with the same tag, so one per conversation wherever it comes from. */
const byWorker =
  !possible && window.isSecureContext && 'Notification' in window && 'serviceWorker' in navigator;
const worker = '/push-worker.js';

/** Notifications of the system. */
export class BrowserNotifications implements Notifications {
  readonly #listeners = new Set<() => void>();
  readonly #onClick: () => void;

  /** @param onClick What a click on a notification does; by default the page comes to the front.
   * A program with a window of its own may show that window instead. */
  constructor({ onClick = () => window.focus() }: { onClick?: () => void } = {}) {
    this.#onClick = onClick;
    if (possible) {
      // Also when the person decides in another page or in the settings of the browser.
      void navigator.permissions
        ?.query({ name: 'notifications' })
        .then((status) => status.addEventListener('change', this.#changed))
        .catch(() => undefined);
    }
  }

  get permission() {
    return possible ? Notification.permission : 'impossible';
  }

  onChange(listener: () => void) {
    this.#listeners.add(listener);
    return () => this.#listeners.delete(listener);
  }

  async ask() {
    if (possible) {
      await Notification.requestPermission();
      this.#changed();
    }
  }

  show({ call, name, type, silent }: ShownCall, signal: AbortSignal) {
    return new Promise<boolean>((resolve) => {
      // It stays until the call is answered or over.
      const notification = new Notification(`${name} is calling`, {
        body: type === 'video' ? 'Video call' : 'Audio call',
        tag: call,
        silent,
        requireInteraction: true,
      });
      notification.onshow = () => resolve(true);
      notification.onerror = () => resolve(false);
      notification.onclick = () => {
        this.#onClick();
        notification.close();
      };
      const close = () => {
        notification.close();
        resolve(false);
      };
      signal.addEventListener('abort', close, { once: true });
    });
  }

  get showsMessages() {
    return (possible || byWorker) && Notification.permission === 'granted';
  }

  showMessages({ conversation, sender, count, kind }: ShownMessages, onOpen: () => void) {
    // The tag is the one of the service worker: one notification per conversation, wherever it comes from.
    this.#showAbout(
      messagesTitle(sender, count),
      {
        body: whereText(kind),
        tag: `nexus-message-${conversation}`,
        data: { conversation, count },
      },
      onOpen,
    );
  }

  showHuddle({ id, conversation, startedBy, kind }: ShownHuddle, onOpen: () => void) {
    this.#showAbout(
      huddleTitle(startedBy),
      { body: whereText(kind), tag: `nexus-huddle-${id}`, data: { conversation }, silent: true },
      onOpen,
    );
  }

  /** Of a conversation: a click opens it. Without notifications of its own the page asks the service worker, whose
   * click brings this page and opens the conversation. */
  #showAbout(title: string, options: NotificationOptions, onOpen: () => void) {
    if (!possible) {
      if (byWorker && Notification.permission === 'granted') {
        void navigator.serviceWorker
          .getRegistration(worker)
          .then((registration) => registration?.showNotification(title, options))
          .catch(() => undefined);
      }
      return;
    }
    const notification = new Notification(title, options);
    notification.onclick = () => {
      this.#onClick();
      onOpen();
      notification.close();
    };
  }

  readonly #changed = () => this.#listeners.forEach((listener) => listener());
}

/** As the service worker says it. */
export const messagesTitle = (sender: string, count: number) =>
  count > 1 ? `New messages from ${sender}` : `New message from ${sender}`;

/** As the service worker says it. */
export const huddleTitle = (startedBy: string) => `${startedBy || 'Someone'} started a huddle`;

/** Where the messages are, never which group or channel. */
const whereText = (kind: string) =>
  kind === 'group' ? 'In a group' : kind === 'channel' ? 'In a channel' : undefined;
