import { useEffect, useState, useSyncExternalStore, type ReactNode } from 'react';
import { isOver, type Client } from '../app';
import { initials } from './initials';
import { CallCard } from './CallCard';
import { ContactDetail, ContactList, type Shown } from './Contacts';
import { Devices } from './Devices';
import { History } from './History';
import { Icon, type IconName } from './icons';
import { Settings } from './Settings';
import { SignIn } from './SignIn';
import { useTheme } from './theme';

const pages = ['contacts', 'history', 'devices', 'settings'] as const;
type Page = (typeof pages)[number];
const pageNames: Record<Page, string> = {
  contacts: 'Contacts',
  history: 'History',
  devices: 'Devices',
  settings: 'Settings',
};
const pageIcons: Record<Page, IconName> = {
  contacts: 'users',
  history: 'history',
  devices: 'devices',
  settings: 'settings',
};

export function App({ client }: { client: Client }) {
  const state = useSyncExternalStore(client.subscribe, client.getState);
  const { account, offeredCode, user, connected, call, doubtful, link, history } = state;
  const { ringing, silenced, soundBlocked } = state;
  const { theme, shown, choose } = useTheme();
  const [page, setPage] = useState<Page>('contacts');
  /** Whom the user has chosen, and during which call: a new call takes the details. */
  const [chosen, setChosen] = useState<{ person: Shown | null; during: string | null }>({
    person: null,
    during: null,
  });
  /** Where list and details do not fit beside each other: the details are shown. */
  const [details, setDetails] = useState(false);
  useEffect(() => client.start(), [client]);

  const unanswered = call?.role === 'recipient' && ['connecting', 'ringing'].includes(call.state);
  const { becomesMeeting } = client;
  const calling = unanswered && !doubtful && !becomesMeeting;
  const missed = history.unseen > 0 ? `(${history.unseen}) ` : '';
  const title = calling ? `${call.otherUser.displayName} is calling` : `${missed}Meety Nexus`;
  const free = connected && (!call || isOver(call));

  const topBar = (
    <header className="top">
      <h1 className="brand">
        <img
          className="logo"
          src={`/branding/meety-nexus-logo-${shown}.svg`}
          alt="Meety Nexus"
          width="745"
          height="145"
        />
      </h1>
      <span className="grow" />
      {account === 'signedIn' && !becomesMeeting && (
        <p role="status" className="status">
          <i className={connected ? 'dot' : 'dot off'} />
          {connected ? 'Connected' : 'Not connected'}
        </p>
      )}
      {!becomesMeeting && (
        <button
          className="icon"
          aria-label={shown === 'dark' ? 'Light theme' : 'Dark theme'}
          title={shown === 'dark' ? 'Light theme' : 'Dark theme'}
          onClick={() => choose(shown === 'dark' ? 'light' : 'dark')}
        >
          <Icon name={shown === 'dark' ? 'sun' : 'moon'} />
        </button>
      )}
    </header>
  );

  if (account !== 'signedIn' || becomesMeeting) {
    return (
      <div className="shell plain">
        <title>{title}</title>
        {topBar}
        <main className="center">
          {account === 'checking' && <p role="status">Connecting…</p>}
          {account === 'signedOut' && (
            <SignIn key={offeredCode} client={client} offeredCode={offeredCode} />
          )}
          {account === 'signedIn' && (!call || unanswered) && <p>Starting the call…</p>}
          {account === 'signedIn' && call && !unanswered && (
            <CallCard
              key={call.id}
              client={client}
              call={call}
              doubtful={doubtful}
              link={link}
              connected={connected}
              rings={false}
            />
          )}
        </main>
      </div>
    );
  }

  // The present call is shown once: in the details of its person, or above everything else.
  const onContacts = page === 'contacts';
  const callInDetails =
    onContacts && !!call && (chosen.during !== call.id || chosen.person?.id === call.otherUser.id);
  const callCard = (floating: boolean): ReactNode =>
    call && (
      <CallCard
        key={call.id}
        client={client}
        call={call}
        doubtful={doubtful}
        link={link}
        connected={connected}
        rings={calling && !!ringing?.sound && !soundBlocked && silenced !== call.id}
        floating={floating}
      />
    );
  const detailPerson: Shown | null = callInDetails ? call.otherUser : chosen.person;
  const go = (next: Page) => {
    setPage(next);
    setDetails(false);
  };

  return (
    <div className="shell">
      <title>{title}</title>
      {topBar}
      <nav className="rail" aria-label="Pages">
        {pages.map((name) => (
          <button
            key={name}
            className={name === 'settings' ? 'nav last' : 'nav'}
            aria-current={name === page ? 'page' : undefined}
            aria-label={
              name === 'history' && history.unseen > 0
                ? `History, ${history.unseen} missed`
                : undefined
            }
            onClick={() => go(name)}
          >
            <Icon name={pageIcons[name]} />
            {pageNames[name]}
            {name === 'history' && history.unseen > 0 && (
              <span className="count" aria-hidden="true">
                {history.unseen}
              </span>
            )}
          </button>
        ))}
        {user && (
          <span
            className="avatar account"
            title={user.displayName}
            data-initials={initials(user.displayName)}
            aria-hidden="true"
          />
        )}
      </nav>
      <main className={onContacts && (details || callInDetails) ? 'stage details' : 'stage'}>
        <div className="notices">
          {!connected && <p className="banner">Not connected. You cannot be called.</p>}
          {soundBlocked && ringing?.sound && (
            <p className="banner info">
              <button className="secondary" onClick={() => void client.allowSound()}>
                Turn on sound
              </button>
              Otherwise calls do not ring here.
            </p>
          )}
          {offeredCode && (
            <div className="banner info" role="group" aria-label="Code">
              <p>
                This browser is signed in already. To use the code from the link, sign out under
                “Devices”.
              </p>
              <button className="secondary" onClick={client.dropCode}>
                Close
              </button>
            </div>
          )}
        </div>
        {onContacts && (
          <>
            <ContactList
              client={client}
              contacts={state.contacts}
              selected={detailPerson?.id ?? null}
              select={(person) => {
                setChosen({ person, during: call?.id ?? null });
                setDetails(true);
              }}
              free={free}
            />
            <ContactDetail
              key={detailPerson?.id}
              client={client}
              person={detailPerson}
              contacts={state.contacts}
              calls={history.calls}
              free={free}
              connected={connected}
              call={callInDetails ? callCard(false) : null}
              back={() => {
                setDetails(false);
                setChosen({ person: null, during: call?.id ?? null });
              }}
            />
          </>
        )}
        {page === 'history' && (
          <History client={client} history={history} free={free} connected={connected} />
        )}
        {page === 'devices' && (
          <Devices client={client} devices={state.devices} connected={connected} />
        )}
        {page === 'settings' && (
          <Settings
            client={client}
            user={user}
            ringing={ringing}
            notifications={state.notifications}
            connected={connected}
            theme={theme}
            chooseTheme={choose}
          />
        )}
        {!callInDetails && callCard(true)}
      </main>
      <footer className="footer">
        <i className={connected ? 'dot' : 'dot off'} />
        {connected ? 'Connected to Nexus' : 'No connection to Nexus'}
        <span className="grow" />
        {user && <span>{user.displayName}</span>}
      </footer>
    </div>
  );
}
