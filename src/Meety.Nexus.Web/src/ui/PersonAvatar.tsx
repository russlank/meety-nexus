import { Avatar } from '@meety-labs/ui';
import { pictureAddress } from './contactView';
import { useOnline } from './presence';

/**
 * A person with their picture, or with initials. The address is the same wherever the client runs:
 * its page reaches the Client API at its own address. Servers before 0.5 send no `picture`.
 */
export function PersonAvatar({
  person: { id, displayName, picture },
  online,
  size,
  shape,
}: {
  person: { id: string; displayName: string; picture?: string | null };
  /**
   * Known to be connected; say it in a text, too. Unset: as presence knows it, except in a stack of
   * several people (`round`), where the marks would crowd.
   */
  online?: boolean;
  size?: 'compact' | 'small' | 'large';
  /** Round in a stack of several people. */
  shape?: 'round';
}) {
  const known = useOnline();
  return (
    <Avatar
      name={displayName}
      toneKey={id}
      size={size}
      shape={shape}
      online={online ?? (shape !== 'round' && known.has(id))}
      picture={pictureAddress(id, picture)}
    />
  );
}
