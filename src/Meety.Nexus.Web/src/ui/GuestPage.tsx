import { useEffect, useState } from 'react';
import { AppShell, Button, ErrorMessage, TextField, TopBar } from '@meety-labs/ui';
import type { GuestEntry } from '../app';
import { problemText } from './texts';
import { useTheme } from './theme';
import { useAction } from './useAction';

/** As the server takes it. */
const maxName = 50;

/**
 * The page of a guest link, `#guest=<token>`: without an account, a guest gives a name and enters the huddle on
 * Meety's page, which this page becomes.
 */
export function GuestPage({
  entry,
  enter,
}: {
  entry: GuestEntry;
  /** Opens Meety's page in place of this one. */
  enter: (link: string) => void;
}) {
  const { shown } = useTheme();
  const [title, setTitle] = useState<string | null | undefined>(undefined);
  const [refused, setRefused] = useState('');
  const [name, setName] = useState('');
  const joining = useAction();

  useEffect(() => {
    const life = new AbortController();
    entry.title(life.signal).then(setTitle, (error: unknown) => {
      if (!life.signal.aborted) setRefused(problemText(error));
    });
    return () => life.abort();
  }, [entry]);

  const where = title ? `Huddle in ${title}` : 'Huddle';
  return (
    <AppShell
      header={
        <TopBar
          brand={
            <h1 className="brand">
              <img
                className="logo"
                src={`/branding/meety-nexus-logo-${shown}.svg`}
                alt="Meety Nexus"
                width="745"
                height="145"
              />
            </h1>
          }
        />
      }
    >
      <title>{`${where} · Meety Nexus`}</title>
      <div className="center">
        {refused ? (
          <p role="alert">{refused}</p>
        ) : title === undefined ? (
          <p role="status">Connecting…</p>
        ) : (
          <form
            className="signin"
            onSubmit={(event) => {
              event.preventDefault();
              void joining.run(async () => enter(await entry.admit(name)));
            }}
          >
            <h2>{where}</h2>
            <p>You join as a guest.</p>
            <TextField
              label="Your name"
              value={name}
              onChange={(event) => setName(event.target.value)}
              maxLength={maxName}
              autoComplete="name"
              required
            />
            <ErrorMessage>{joining.problem}</ErrorMessage>
            <Button type="submit" variant="primary" disabled={joining.busy || !name.trim()}>
              Join
            </Button>
          </form>
        )}
      </div>
    </AppShell>
  );
}
