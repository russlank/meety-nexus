import { useEffect, useState } from 'react';
import { Avatar, Button, ErrorMessage, ItemRow, ListHeader, TextField } from '@meety-labs/ui';
import type { Client, NewAddress, Webhook } from '../app';
import { AppEditor, webhookNameLength } from './AppEditor';
import { appPictureAddress } from './contactView';
import { problemText, whenText } from './texts';
import { useAction } from './useAction';
import { webhookExamples } from './webhookExamples';

/** An address of an app, shown once: a new app's, or a replaced one. */
type Shown = NewAddress & { id: string; name: string; replaced: boolean };

/** The programs that post in a channel through webhooks. Members see them; owners add and remove them,
 * and see the address of a new one once. */
export function ChannelApps({
  client,
  id,
  owner,
  connected,
}: {
  client: Client;
  id: string;
  owner: boolean;
  connected: boolean;
}) {
  const [webhooks, setWebhooks] = useState<readonly Webhook[] | null>(null);
  const [ownersCreate, setOwnersCreate] = useState(false);
  const [failed, setFailed] = useState('');
  const [name, setName] = useState('');
  const [made, setMade] = useState<Shown | null>(null);
  const [editing, setEditing] = useState<string | null>(null);
  const [copied, setCopied] = useState('');
  const [round, setRound] = useState(0);
  const action = useAction();
  const canChange = connected && !action.busy;

  useEffect(() => {
    const stop = new AbortController();
    client.webhooks(id, stop.signal).then(
      (list) => {
        setWebhooks(list.webhooks);
        setOwnersCreate(list.ownersCreate);
        setFailed('');
      },
      (problem: unknown) => !stop.signal.aborted && setFailed(problemText(problem)),
    );
    return () => stop.abort();
  }, [client, id, round]);

  const again = () => setRound((count) => count + 1);
  const copy = (label: string, text: string) =>
    void client.copy(text).then(
      () => setCopied(`${label} copied.`),
      () => setCopied(`Select the text to copy it.`),
    );
  // A new app's address below the list; a replaced one in its editor.
  const shown = (address: Shown) => (
    <div
      className="newapp"
      role="group"
      aria-label={address.replaced ? `New address of ${address.name}` : `New app ${address.name}`}
    >
      <p>
        {address.replaced ? 'The new address' : address.name}: shown only now. Whoever has the token
        or the address can post here.
      </p>
      <Copyable label="Token" text={address.token} copy={copy} />
      <Copyable label="Address" text={address.url} copy={copy} />
      {webhookExamples(address.url, address.token, address.name).map((example) => (
        <Copyable key={example.label} label={example.label} text={example.code} copy={copy} block />
      ))}
      <small role="status">{copied}</small>
      {!address.replaced && (
        <span className="actions">
          <Button onClick={() => setMade(null)}>Done</Button>
        </span>
      )}
    </div>
  );
  if (!webhooks) return <ErrorMessage>{failed}</ErrorMessage>;
  if (webhooks.length === 0 && !(owner && ownersCreate)) return null;

  return (
    <section aria-labelledby={`apps-${id}`}>
      <ListHeader count={webhooks.length}>
        <span id={`apps-${id}`}>Apps</span>
      </ListHeader>
      {webhooks.map((webhook) => (
        <ItemRow
          key={webhook.id}
          leading={
            <Avatar
              name={webhook.name}
              toneKey={webhook.id}
              picture={appPictureAddress(id, webhook.id, webhook.picture)}
              size="compact"
              shape="square"
            />
          }
          title={webhook.name}
          meta={madeText(webhook)}
          below={
            editing === webhook.id && (
              <AppEditor
                client={client}
                channel={id}
                app={webhook}
                connected={connected}
                onChanged={again}
                onAddress={(address) => {
                  setMade({ ...address, id: webhook.id, name: webhook.name, replaced: true });
                  setCopied('');
                }}
              >
                {made?.replaced && made.id === webhook.id && shown(made)}
              </AppEditor>
            )
          }
          trailing={
            owner &&
            (editing === webhook.id ? (
              <Button
                onClick={() => {
                  setEditing(null);
                  if (made?.replaced) setMade(null);
                }}
              >
                Done
              </Button>
            ) : (
              <span className="buttons">
                <Button
                  disabled={!canChange}
                  aria-label={`Edit ${webhook.name}`}
                  onClick={() => {
                    setEditing(webhook.id);
                    setMade(null);
                  }}
                >
                  Edit
                </Button>
                <Button
                  variant="danger"
                  disabled={!canChange}
                  onClick={() =>
                    void action.run(async () => {
                      await client.removeWebhook(id, webhook.id);
                      again();
                    })
                  }
                >
                  Remove
                </Button>
              </span>
            ))
          }
        />
      ))}
      {made && !made.replaced && shown(made)}
      {owner && ownersCreate && !made && (
        <form
          className="rename"
          onSubmit={(event) => {
            event.preventDefault();
            void action.run(async () => {
              const created = await client.createWebhook(id, name);
              setMade({
                url: created.url,
                token: created.token,
                id: created.webhook.id,
                name: created.webhook.name,
                replaced: false,
              });
              setEditing(null);
              setName('');
              setCopied('');
              again();
            });
          }}
        >
          <TextField
            label="App name"
            value={name}
            maxLength={webhookNameLength}
            required
            onChange={(event) => setName(event.target.value)}
          />
          <Button type="submit" disabled={!canChange || !name.trim()}>
            Add
          </Button>
        </form>
      )}
      <ErrorMessage>{action.problem || failed}</ErrorMessage>
    </section>
  );
}

/** A secret or an example to copy, with its name. */
function Copyable({
  label,
  text,
  copy,
  block = false,
}: {
  label: string;
  text: string;
  copy: (label: string, text: string) => void;
  block?: boolean;
}) {
  return (
    <figure className="copyable">
      <figcaption>
        {label}
        <Button aria-label={`Copy ${label}`} onClick={() => copy(label, text)}>
          Copy
        </Button>
      </figcaption>
      {block ? (
        <pre>
          <code>{text}</code>
        </pre>
      ) : (
        <code>{text}</code>
      )}
    </figure>
  );
}

function madeText(webhook: Webhook) {
  const used = webhook.lastUsedAt ? `last post ${whenText(webhook.lastUsedAt)}` : 'no posts yet';
  return webhook.createdBy
    ? `By ${webhook.createdBy.displayName}, ${used}`
    : `By an administrator, ${used}`;
}
