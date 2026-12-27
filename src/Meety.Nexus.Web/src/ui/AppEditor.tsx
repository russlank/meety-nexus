import { useRef, useState } from 'react';
import { Button, ErrorMessage, InlineConfirm, TextField } from '@meety-labs/ui';
import type { Client, NewAddress, Webhook } from '../app';
import { smallPicture } from './smallPicture';
import { useAction } from './useAction';

/** As the server allows. */
export const webhookNameLength = 80;

/** What an owner changes of an app of a channel: its name, its picture, its address. A new address is
 * handed to `onAddress` (shown once); the old one stops at once. */
export function AppEditor({
  client,
  channel,
  app,
  connected,
  onChanged,
  onAddress,
  onDone,
}: {
  client: Client;
  channel: string;
  app: Webhook;
  connected: boolean;
  onChanged: () => void;
  onAddress: (address: NewAddress) => void;
  onDone: () => void;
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
          label="App name"
          value={name}
          maxLength={webhookNameLength}
          required
          onChange={(event) => setName(event.target.value)}
        />
        <Button type="submit" disabled={!canChange || !name.trim() || name.trim() === app.name}>
          Save
        </Button>
      </form>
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
          Choose picture
        </Button>
        {app.picture && (
          <Button
            disabled={!canChange}
            onClick={() => change(() => client.removeWebhookPicture(channel, app.id))}
          >
            Remove picture
          </Button>
        )}
        {!replacing && (
          <Button disabled={!canChange} onClick={() => setReplacing(true)}>
            Replace address
          </Button>
        )}
        <Button onClick={onDone}>Done</Button>
      </span>
      {replacing && (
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
          The old address stops working at once.
        </InlineConfirm>
      )}
      <ErrorMessage>{action.problem}</ErrorMessage>
    </div>
  );
}
