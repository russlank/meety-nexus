import { useEffect, useState, useSyncExternalStore } from 'react';

export const themes = ['system', 'light', 'dark'] as const;
export type Theme = (typeof themes)[number];

const key = 'nexus.theme';
const darkQuery = '(prefers-color-scheme: dark)';

/** Only this browser: other devices may sit in other light. */
function stored(): Theme {
  try {
    return themes.find((theme) => theme === localStorage.getItem(key)) ?? 'system';
  } catch {
    return 'system';
  }
}

function systemIsDark() {
  return typeof matchMedia === 'function' && matchMedia(darkQuery).matches;
}

function onSystemChange(listener: () => void) {
  if (typeof matchMedia !== 'function') {
    return () => undefined;
  }
  const query = matchMedia(darkQuery);
  query.addEventListener('change', listener);
  return () => query.removeEventListener('change', listener);
}

/** The chosen theme, and the one that is shown. */
export function useTheme() {
  const [theme, setTheme] = useState(stored);
  const dark = useSyncExternalStore(onSystemChange, systemIsDark);
  const shown = theme === 'system' ? (dark ? 'dark' : 'light') : theme;

  useEffect(() => {
    document.documentElement.dataset.theme = shown;
  }, [shown]);

  const choose = (chosen: Theme) => {
    setTheme(chosen);
    try {
      if (chosen === 'system') {
        localStorage.removeItem(key);
      } else {
        localStorage.setItem(key, chosen);
      }
    } catch {
      // Then it lasts until the page is closed.
    }
  };
  return { theme, shown, choose } as const;
}
