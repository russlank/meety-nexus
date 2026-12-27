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
  stacked = false,
}: {
  person: { id: string; displayName: string; picture?: string | null };
  /**
   * Known to be connected; say it in a text, too. Unset: as presence knows it, except in a stack of
   * several people, where the marks would crowd.
   */
  online?: boolean;
  size?: 'compact' | 'small' | 'large';
  /** One of a stack of several people. */
  stacked?: boolean;
}) {
  const known = useOnline();
  // People are round; conversations keep the rounded square, apps have sharper corners.
  return (
    <Avatar
      name={displayName}
      toneKey={id}
      size={size}
      shape="round"
      online={online ?? (!stacked && known.has(id))}
      picture={pictureAddress(id, picture)}
    />
  );
}
