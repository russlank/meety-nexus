import { useEffect, useState } from 'react';
import { Avatar, Button, ErrorMessage, ItemRow, ListHeader, TextField } from '@meety-labs/ui';
import type { Client, NewWebhook, Webhook } from '../app';
import { problemText, whenText } from './texts';
import { useAction } from './useAction';
import { webhookExamples } from './webhookExamples';

/** As the server allows. */
export const webhookNameLength = 80;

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
  const [made, setMade] = useState<NewWebhook | null>(null);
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
            <Avatar name={webhook.name} toneKey={webhook.id} size="compact" shape="square" />
          }
          title={webhook.name}
          meta={madeText(webhook)}
          trailing={
            owner && (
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
            )
          }
        />
      ))}
      {made && (
        <div className="newapp" role="group" aria-label={`New app ${made.webhook.name}`}>
          <p>
            {made.webhook.name}: shown only now. Whoever has the token or the address can post here.
          </p>
          <Copyable label="Token" text={made.token} copy={copy} />
          <Copyable label="Address" text={made.url} copy={copy} />
          {webhookExamples(made.url, made.token).map((example) => (
            <Copyable
              key={example.label}
              label={example.label}
              text={example.code}
              copy={copy}
              block
            />
          ))}
          <small role="status">{copied}</small>
          <span className="actions">
            <Button onClick={() => setMade(null)}>Done</Button>
          </span>
        </div>
      )}
      {owner && ownersCreate && !made && (
        <form
          className="rename"
          onSubmit={(event) => {
            event.preventDefault();
            void action.run(async () => {
              setMade(await client.createWebhook(id, name));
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
