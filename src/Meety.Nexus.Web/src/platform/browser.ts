import type { HuddleTarget, Platform } from '../app';
import { BrowserNotifications } from './notifications';
import { browserPush, closeShown } from './push';
import { isSeen, onSeen } from './seen';
import { BrowserSound } from './sound';
import { thumbnail } from './thumbnail';

/** Marks the page that waits for a meeting. */
const meetingPage = '#meeting';

/** Marks the page that becomes the meeting of a huddle: `#huddle=start.<conversation>` or `#huddle=join.<huddle>`. */
const huddlePage = (address: string): HuddleTarget | null => {
  const [, action, id] = /^#huddle=(start|join)\.([\w-]+)$/.exec(address) ?? [];
  return !id ? null : action === 'start' ? { start: id } : { join: id };
};
const huddleAddress = (target: HuddleTarget) =>
  `#huddle=${'start' in target ? `start.${target.start}` : `join.${target.join}`}`;

/** A code to sign in, or that of an invitation: the form finds out which. */
const codeIn = (address: string) => /^#(?:code|invite)=([\w-]+)$/.exec(address)?.[1];

/** The token of a guest link, `#guest=<token>`: the page is a guest's, without an account. */
export const guestToken = (address: string) => /^#guest=([\w.-]+)$/.exec(address)?.[1] ?? null;

/** Between the pages of this browser. */
const silence = new BroadcastChannel('nexus-silence');

export const browser: Platform = {
  deviceName: nameOf(navigator.userAgent),
  isVisible: () => document.visibilityState === 'visible',
  onVisible: (listener) => {
    const changed = () => {
      if (document.visibilityState === 'visible') {
        listener();
      }
    };
    document.addEventListener('visibilitychange', changed);
    return () => document.removeEventListener('visibilitychange', changed);
  },
  isSeen,
  onSeen,
  onOnline: (listener) => {
    window.addEventListener('online', listener);
    return () => window.removeEventListener('online', listener);
  },
  onWake: (listener) => {
    // While some computers sleep, `performance.now()` and all timers stand still. The time of day does not.
    const lead = () => Date.now() - performance.now();
    let last = lead();
    const timer = setInterval(() => {
      const now = lead();
      if (now - last > 5_000) {
        listener();
      }
      last = now;
    }, 1_000);
    return () => clearInterval(timer);
  },
  becomesMeeting: location.hash === meetingPage || huddlePage(location.hash) !== null,
  huddlePage: huddlePage(location.hash),
  // An installed web app has no tab to close: it comes back to the call.
  departure:
    typeof matchMedia === 'function' && matchMedia('(display-mode: standalone)').matches
      ? 'return'
      : 'closeOrReturn',
  openMeetingPage: () => {
    const page = window.open(`/${meetingPage}`, '_blank');
    return () => page?.close();
  },
  openHuddlePage: (target) => {
    const page = window.open(`/${huddleAddress(target)}`, '_blank');
    return () => page?.close();
  },
  onCode: (listener) => {
    const look = () => {
      const code = codeIn(location.hash);
      if (code) {
        listener(code);
      }
    };
    look();
    window.addEventListener('hashchange', look);
    return () => window.removeEventListener('hashchange', look);
  },
  onOpenConversation: (listener) => {
    const look = () => {
      const id = /^#conversation=([0-9a-f-]{36})$/.exec(location.hash)?.[1];
      if (id) {
        history.replaceState(null, '', '/');
        listener(id);
      }
    };
    const told = ({ data }: MessageEvent) => {
      const id: unknown = (data as { openConversation?: unknown } | null)?.openConversation;
      if (typeof id === 'string') listener(id);
    };
    look();
    window.addEventListener('hashchange', look);
    navigator.serviceWorker?.addEventListener('message', told);
    return () => {
      window.removeEventListener('hashchange', look);
      navigator.serviceWorker?.removeEventListener('message', told);
    };
  },
  forgetCode: () => {
    if (codeIn(location.hash)) {
      history.replaceState(null, '', '/');
    }
  },
  copy: (text) => navigator.clipboard.writeText(text),
  enter: (link) => {
    window.opener = null; // Meety gets no hold on Nexus.
    location.replace(link);
  },
  reload: () => location.reload(),
  leave: () => {
    window.close();
    location.replace('/'); // For a page that the browser does not let close itself.
  },
  sound: new BrowserSound(),
  thumbnail,
  notifications: new BrowserNotifications(),
  push: browserPush(),
  badge: (count) => {
    // Only installed apps have an icon; elsewhere the browser ignores it or lacks it.
    if ('setAppBadge' in navigator) {
      void (count > 0 ? navigator.setAppBadge(count) : navigator.clearAppBadge()).catch(
        () => undefined,
      );
    }
    if (count === 0 && window.isSecureContext) {
      void closeShown((tag) => tag === 'nexus-missed').catch(() => undefined);
    }
  },
  alone: async (name, signal, work) => {
    // Missing without HTTPS. Then every page rings, which is better than none.
    if (!('locks' in navigator)) {
      await work();
      return;
    }
    await navigator.locks.request(name, { signal }, work).catch((error: unknown) => {
      if (!signal.aborted) {
        throw error;
      }
    });
  },
  shareSilence: (call) => silence.postMessage(call),
  onSilence: (listener) => {
    const told = ({ data }: MessageEvent) => listener(String(data));
    silence.addEventListener('message', told);
    return () => silence.removeEventListener('message', told);
  },
};

/** Good enough to tell the own devices apart. The order matters: most browsers also name others. */
export function nameOf(userAgent: string) {
  const first = (names: [RegExp, string][]) =>
    names.find(([pattern]) => pattern.test(userAgent))?.[1];
  const program = first([
    [/Edg/, 'Edge'],
    [/Firefox|FxiOS/, 'Firefox'],
    [/Chrome|CriOS/, 'Chrome'],
    [/Safari/, 'Safari'],
  ]);
  const system = first([
    [/iPhone/, 'iPhone'],
    [/iPad/, 'iPad'],
    [/Android/, 'Android'],
    [/Windows/, 'Windows'],
    [/Mac OS/, 'Mac'],
    [/Linux/, 'Linux'],
  ]);
  return `${program ?? 'Browser'}${system ? ` on ${system}` : ''}`;
}
