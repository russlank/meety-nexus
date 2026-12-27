import { IconButton, ListHeader, useSidebarFold } from '@meety-labs/ui';
import type { ReactNode } from 'react';
import { Icon } from './icons';

/** The top of the conversation list: its name, its buttons and what folds it. Folded, the buttons stand in a column. */
export function ListTop({
  unread,
  onNew,
  onChannels,
}: {
  unread: number;
  onNew: () => void;
  onChannels: () => void;
}) {
  const { folded, foldable, toggle } = useSidebarFold();
  const buttons = (
    <>
      <IconButton label="New conversation" icon={<Icon name="group" />} onClick={onNew} />
      <IconButton label="Channels" icon={<Icon name="channel" />} onClick={onChannels} />
      {/* Not where the list is the whole page, as on phones: it cannot fold there. */}
      {foldable && (
        <IconButton
          label={folded ? 'Unfold the list' : 'Fold the list'}
          icon={<Icon name={folded ? 'unfold' : 'fold'} />}
          onClick={toggle}
        />
      )}
    </>
  );
  return folded ? (
    <div className="listhead listhead-folded">{buttons}</div>
  ) : (
    <div className="listhead">
      <ListHeader count={unread > 0 ? `${unread} unread` : undefined}>Messages</ListHeader>
      <span className="listactions">{buttons}</span>
    </div>
  );
}

/** Only while the list is not folded, such as notes and buttons with text. */
export function Unfolded({ children }: { children: ReactNode }) {
  return useSidebarFold().folded ? null : children;
}
