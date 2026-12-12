import { useEffect, useState } from 'react';
import {
  ringTones,
  type Client,
  type Notifications,
  type Person,
  type Ringing,
  type RingTone,
} from '../app';
import { themes, type Theme } from './theme';
import { toneNames } from './texts';
import { useAction } from './useAction';

const themeNames: Record<Theme, string> = { system: 'As the system', light: 'Light', dark: 'Dark' };

export function Settings({
  client,
  user,
  ringing,
  notifications,
  connected,
  theme,
  chooseTheme,
}: {
  client: Client;
  user: Person | null;
  ringing: Ringing | null;
  notifications: Notifications['permission'];
  connected: boolean;
  theme: Theme;
  chooseTheme: (theme: Theme) => void;
}) {
  const { problem, run } = useAction();
  const [version, setVersion] = useState('');
  useEffect(() => {
    const stop = new AbortController();
    client.version(stop.signal).then(
      (known) => !stop.signal.aborted && setVersion(known),
      () => undefined,
    );
    return () => stop.abort();
  }, [client]);

  return (
    <section className="page" aria-labelledby="settings">
      <p className="eyebrow">Preferences</p>
      <h2 className="title" id="settings">
        Settings
      </h2>

      <h3>Appearance</h3>
      <div className="setting">
        <label className="grow" htmlFor="theme">
          Theme
        </label>
        <select
          id="theme"
          value={theme}
          onChange={({ target }) => chooseTheme(target.value as Theme)}
        >
          {themes.map((choice) => (
            <option key={choice} value={choice}>
              {themeNames[choice]}
            </option>
          ))}
        </select>
      </div>

      {ringing && (
        <section aria-labelledby="ringing">
          <h3 id="ringing">Ringing</h3>
          <label className="setting">
            <span className="grow">Sound for incoming calls</span>
            <input
              className="switch"
              type="checkbox"
              checked={ringing.sound}
              disabled={!connected}
              onChange={({ target }) =>
                void run(() => client.changeRinging({ sound: target.checked }))
              }
            />
          </label>
          <div className="setting">
            <label className="grow" htmlFor="tone">
              Tone
            </label>
            <select
              id="tone"
              value={ringing.tone}
              disabled={!connected || !ringing.sound}
              onChange={({ target }) => {
                const tone = target.value as RingTone;
                void client.previewTone(tone);
                void run(() => client.changeRinging({ tone }));
              }}
            >
              {ringTones.map((tone) => (
                <option key={tone} value={tone}>
                  {toneNames[tone]}
                </option>
              ))}
            </select>
            <button
              className="secondary"
              disabled={!ringing.sound}
              onClick={() => void client.previewTone(ringing.tone)}
            >
              Play
            </button>
          </div>
          <div className="setting">
            <span className="grow">
              Notifications
              <span className="meta">
                {notifications === 'granted' && 'Notifications are on in this browser.'}
                {notifications === 'denied' && 'This browser blocks notifications from Nexus.'}
                {notifications === 'default' && 'To see calls while you use another program.'}
                {notifications === 'impossible' && 'This browser has none.'}
              </span>
            </span>
            {notifications === 'default' && (
              <button className="secondary" onClick={() => void client.allowNotifications()}>
                Turn on notifications
              </button>
            )}
          </div>
          <p className="problem" role="alert">
            {problem}
          </p>
        </section>
      )}

      <div className="about">
        <h3>About</h3>
        {user && (
          <div className="setting">
            <span className="grow small">Signed in as</span>
            <strong>{user.displayName}</strong>
          </div>
        )}
        <div className="setting">
          <span className="grow small">Meety Nexus</span>
          <strong className="version">{version}</strong>
        </div>
      </div>
    </section>
  );
}
