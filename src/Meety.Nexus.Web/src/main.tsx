import '@fontsource-variable/manrope';
import '@meety-labs/ui/styles.css';
import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { Client, guestEntry } from './app';
import { browser, guestToken } from './platform/browser';
import { browserInstaller } from './platform/install';
import { takeShared } from './platform/share';
import { Api } from './protocol';
import { App } from './ui/App';
import { Apps } from './ui/Apps';
import { GuestPage } from './ui/GuestPage';
import './ui/styles.css';

const root = document.getElementById('root');
if (!root) {
  throw new Error('Missing #root element');
}

// Before anything waits: the browser offers to install the app only once, early.
const installer = browserInstaller({ window, navigator });
const api = new Api({ client: `web/${__NEXUS_VERSION__}` });
const guest = guestToken(location.hash);
const shared = guest ? null : takeShared(location, history);

createRoot(root).render(
  <StrictMode>
    {guest ? (
      <GuestPage entry={guestEntry(api, guest)} enter={(link) => location.assign(link)} />
    ) : (
      <App
        client={new Client(api, browser)}
        extraSettings={<Apps installer={installer} />}
        shared={shared}
      />
    )}
  </StrictMode>,
);
