import type { ChannelInfo, Session } from '../api';
import { Refused } from '../api';
import { timeText } from './texts';

/** The longest channel name and topic, as the server takes them. */
export const nameLength = 80;
export const topicLength = 250;

/** The user to own a channel, by login name. */
export async function ownerNamed(session: Session, loginName: string) {
  const user = await session.requests.userNamed(loginName.trim());
  if (!user || user.disabled) {
    throw new Refused('user-not-found', `No user ${loginName.trim()} who can sign in.`);
  }
  return user;
}

export const stateText = (channel: ChannelInfo) =>
  [
    channel.archivedAt && `Archived ${timeText(channel.archivedAt)}`,
    channel.joinsNewUsers && 'New users join',
    channel.members > 0 && channel.owners === 0 && 'No owner',
  ]
    .filter(Boolean)
    .join(', ');
