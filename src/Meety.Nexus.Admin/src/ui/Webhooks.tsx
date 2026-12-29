import { useCallback, useState } from 'react';
import type { MadeWebhookAnswer, NewAddressAnswer, Session, WebhookListAnswer } from '../api';
import { nameLength } from './channelRules';
import { useAction, useLoaded } from './hooks';
import { Field, PageTitle, ProblemLine } from './parts';
import { timeText } from './texts';
import { webhookExamples } from './webhookExamples';

/** Webhooks of all channels: where they post and who made them, never what they posted. */
export function Webhooks({ session }: { session: Session }) {
  const load = useCallback(
    (signal: AbortSignal) => session.requests.webhooks(undefined, signal),
    [session],
  );
  const { value, problem, reload } = useLoaded(session, load);
  return (
    <main>
      <PageTitle>Webhooks</PageTitle>
      <p>Programs that post in channels. Make one on the page of its channel.</p>
      <ProblemLine text={problem} />
      {value ? (
        <List session={session} first={value} changed={reload} />
      ) : (
        !problem && <p>Loading…</p>
      )}
    </main>
  );
}

function List({
  session,
  first,
  changed,
}: {
  session: Session;
  first: WebhookListAnswer;
  changed: () => void;
}) {
  const [later, setLater] = useState<WebhookListAnswer>();
  const [renaming, setRenaming] = useState<{ id: string; name: string }>();
  const [replaced, setReplaced] = useState<NewAddressAnswer & { name: string }>();
  const { busy, problem, run } = useAction(session);
  const webhooks = [...first.webhooks, ...(later?.webhooks ?? [])];
  const next = (later ?? first).next;
  if (webhooks.length === 0) {
    return <p>No webhooks.</p>;
  }
  return (
    <section className="card">
      <table>
        <thead>
          <tr>
            <th>Name</th>
            <th>Channel</th>
            <th>Made by</th>
            <th>Last used</th>
            <th />
          </tr>
        </thead>
        <tbody>
          {webhooks.map((webhook) => (
            <tr key={webhook.id}>
              <td>
                {renaming?.id === webhook.id ? (
                  <form
                    className="line"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void run(async () => {
                        await session.requests.renameWebhook(webhook.id, renaming.name);
                        setRenaming(undefined);
                        changed();
                      });
                    }}
                  >
                    <Field
                      label="Webhook name"
                      value={renaming.name}
                      onChange={(event) =>
                        setRenaming({ id: webhook.id, name: event.target.value })
                      }
                      maxLength={nameLength}
                      autoComplete="off"
                      required
                    />
                    <button disabled={busy}>Save</button>
                    <button type="button" onClick={() => setRenaming(undefined)}>
                      Cancel
                    </button>
                  </form>
                ) : (
                  <>
                    {webhook.name}
                    {webhook.olderKey && <small> · Older key</small>}
                  </>
                )}
              </td>
              <td>
                <a href={`#/channels/${webhook.channelId}`}>#{webhook.channelName}</a>
              </td>
              <td>{webhook.createdByName ?? 'Administrator'}</td>
              <td>{webhook.lastUsedAt ? timeText(webhook.lastUsedAt) : 'Never'}</td>
              <td>
                <button
                  disabled={busy}
                  aria-label={`Rename ${webhook.name}`}
                  onClick={() => setRenaming({ id: webhook.id, name: webhook.name })}
                >
                  Rename
                </button>
                <button
                  disabled={busy}
                  aria-label={`Replace the address of ${webhook.name}`}
                  onClick={() =>
                    void run(async () => {
                      const address = await session.requests.replaceWebhookAddress(webhook.id);
                      setReplaced({ ...address, name: webhook.name });
                      changed();
                    })
                  }
                >
                  Replace address
                </button>
                <button
                  disabled={busy}
                  onClick={() =>
                    void run(() => session.requests.removeWebhook(webhook.id).then(changed))
                  }
                >
                  Remove
                </button>
              </td>
            </tr>
          ))}
        </tbody>
      </table>
      <small>
        Removing stops it at once; its messages stay. A replaced address stops working at once.
      </small>
      {replaced && (
        <section aria-label={`New address of ${replaced.name}`}>
          <p>Shown only now. Whoever has the token or the address can post as “{replaced.name}”.</p>
          <Secrets url={replaced.url} token={replaced.token} name={replaced.name} />
          <div className="actions">
            <button type="button" onClick={() => setReplaced(undefined)}>
              Done
            </button>
          </div>
        </section>
      )}
      <ProblemLine text={problem} />
      {next && (
        <button
          disabled={busy}
          onClick={() =>
            void run(async () => {
              const more = await session.requests.webhooks(next);
              setLater({
                webhooks: [...(later?.webhooks ?? []), ...more.webhooks],
                next: more.next,
              });
            })
          }
        >
          More
        </button>
      )}
    </section>
  );
}

/** On the page of a channel: a new webhook, its address shown once. */
export function NewWebhook({ session, channel }: { session: Session; channel: string }) {
  const [name, setName] = useState('');
  const [made, setMade] = useState<MadeWebhookAnswer>();
  const { busy, problem, run } = useAction(session);
  return (
    <form
      className="card"
      aria-labelledby="new-webhook"
      onSubmit={(event) => {
        event.preventDefault();
        void run(async () => {
          setMade(await session.requests.createWebhook(channel, name));
          setName('');
        });
      }}
    >
      <h2 id="new-webhook">New webhook</h2>
      {made ? (
        <>
          <p>
            Shown only now. Whoever has the token or the address can post here as “
            {made.webhook.name}”.
          </p>
          <Secrets url={made.url} token={made.token} name={made.webhook.name} />
          <div className="actions">
            <button type="button" onClick={() => setMade(undefined)}>
              Done
            </button>
          </div>
        </>
      ) : (
        <div className="line labelled">
          <Field
            label="Webhook name"
            hint="Shown with its messages."
            value={name}
            onChange={(event) => setName(event.target.value)}
            maxLength={nameLength}
            autoComplete="off"
            required
          />
          <button disabled={busy}>Make</button>
        </div>
      )}
      <ProblemLine text={problem} />
    </form>
  );
}

/** A webhook's token and address with examples, to copy. */
function Secrets({ url, token, name }: { url: string; token: string; name: string }) {
  const [copied, setCopied] = useState('');
  return (
    <>
      {[
        { label: 'Token', code: token },
        { label: 'Address', code: url },
        ...webhookExamples(url, token, name),
      ].map(({ label, code }) => (
        <figure key={label} className="copyable">
          <figcaption>
            {label}
            <button
              type="button"
              aria-label={`Copy ${label}`}
              onClick={() =>
                void navigator.clipboard.writeText(code).then(
                  () => setCopied(`${label} copied.`),
                  () => setCopied('Could not copy. Select the text instead.'),
                )
              }
            >
              Copy
            </button>
          </figcaption>
          <pre>
            <code>{code}</code>
          </pre>
        </figure>
      ))}
      <p role="status">{copied}</p>
    </>
  );
}
