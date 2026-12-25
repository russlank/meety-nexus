import { ErrorMessage, ItemRow, Select } from '@meety-labs/ui';
import type { Client, ConversationDetails, NotifyLevel } from '../app';
import { useAction } from './useAction';

const levels: readonly NotifyLevel[] = ['all', 'mentions', 'nothing'];

const levelNames: Record<NotifyLevel, string> = {
  all: 'All messages',
  mentions: 'Mentions',
  nothing: 'Nothing',
};

/** Which new messages of the conversation notify the own user, on all devices. */
export function NotifyChoice({
  client,
  id,
  details,
  connected,
}: {
  client: Client;
  id: string;
  details: ConversationDetails;
  connected: boolean;
}) {
  const action = useAction();
  const field = `notify-${id}`;
  return (
    <>
      <ItemRow
        title="Notify me of"
        meta={details.notify === 'mentions' ? mentionsHint(details.kind === 'channel') : undefined}
        labelFor={field}
        trailing={
          <Select
            id={field}
            value={details.notify}
            disabled={!connected || action.busy}
            onChange={({ target }) =>
              void action.run(() => client.setNotify(id, target.value as NotifyLevel))
            }
          >
            {levels.map((level) => (
              <option key={level} value={level}>
                {levelNames[level]}
              </option>
            ))}
          </Select>
        }
      />
      <ErrorMessage>{action.problem}</ErrorMessage>
    </>
  );
}

const mentionsHint = (channel: boolean) =>
  channel ? '@your name, @channel, @here and replies to you' : '@your name and replies to you';
