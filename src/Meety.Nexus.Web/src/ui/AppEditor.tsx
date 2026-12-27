import { useRef, useState, type ReactNode } from 'react';
import { Button, ErrorMessage, InlineConfirm, ItemRow, TextField } from '@meety-labs/ui';
import type { Client, NewAddress, Webhook } from '../app';
import { smallPicture } from './smallPicture';
import { useAction } from './useAction';

/** As the server allows. */
export const webhookNameLength = 80;

/** What an owner changes of an app of a channel, in rows like those of the account: its name, its
 * picture, its address. A new address is handed to `onAddress`; `children` show it, once. */
export function AppEditor({
  client,
  channel,
  app,
  connected,
  onChanged,
  onAddress,
  children,
}: {
  client: Client;
  channel: string;
  app: Webhook;
  connected: boolean;
  onChanged: () => void;
  onAddress: (address: NewAddress) => void;
  children?: ReactNode;
}) {
  const [name, setName] = useState(app.name);
  const [replacing, setReplacing] = useState(false);
  const file = useRef<HTMLInputElement>(null);
  const action = useAction();
  const canChange = connected && !action.busy;
  const change = (work: () => Promise<unknown>) =>
    void action.run(async () => {
      await work();
      onChanged();
    });

  return (
    <div className="appeditor" role="group" aria-label={`Edit ${app.name}`}>
      <form
        className="rename"
        onSubmit={(event) => {
          event.preventDefault();
          change(() => client.renameWebhook(channel, app.id, name));
        }}
      >
        <TextField
          label="Name"
          value={name}
          maxLength={webhookNameLength}
          required
          onChange={(event) => setName(event.target.value)}
        />
        <Button type="submit" disabled={!canChange || !name.trim() || name.trim() === app.name}>
          Save
        </Button>
      </form>
      <ItemRow
        density="tight"
        title="Picture"
        meta={app.picture ? 'Shown beside its messages.' : 'Letters until it has one.'}
        trailing={
          <span className="buttons">
            <input
              ref={file}
              type="file"
              accept="image/*"
              hidden
              aria-label="App picture file"
              onChange={({ target }) => {
                const chosen = target.files?.[0];
                target.value = ''; // The same file again is a new choice.
                if (chosen) {
                  change(async () =>
                    client.setWebhookPicture(channel, app.id, await smallPicture(chosen)),
                  );
                }
              }}
            />
            <Button disabled={!canChange} onClick={() => file.current?.click()}>
              Choose
            </Button>
            {app.picture && (
              <Button
                disabled={!canChange}
                aria-label="Remove picture"
                onClick={() => change(() => client.removeWebhookPicture(channel, app.id))}
              >
                Remove
              </Button>
            )}
          </span>
        }
      />
      <ItemRow
        density="tight"
        title="Address"
        meta="A new one is shown once; the old one stops at once."
        trailing={
          !replacing && (
            <Button variant="danger" disabled={!canChange} onClick={() => setReplacing(true)}>
              Replace
            </Button>
          )
        }
        below={
          replacing && (
            <InlineConfirm
              label={`Replace the address of ${app.name}`}
              confirmLabel="Replace"
              tone="danger"
              confirmDisabled={!canChange}
              onCancel={() => setReplacing(false)}
              onConfirm={() =>
                void action.run(async () => {
                  onAddress(await client.replaceWebhookAddress(channel, app.id));
                  setReplacing(false);
                })
              }
            >
              Programs on the old address stop posting until they get the new one.
            </InlineConfirm>
          )
        }
      />
      {children}
      <ErrorMessage>{action.problem}</ErrorMessage>
    </div>
  );
}
