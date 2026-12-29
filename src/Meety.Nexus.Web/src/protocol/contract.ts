import type {
  AccountAnswer,
  AttachmentItem,
  LinkPreviewItem,
  ActionAnswer,
  CallAnswer,
  CallState,
  ContactAnswer,
  HistoryAnswer,
  InvitationAnswer,
  MeetingAnswer as Meeting,
  OwnCodeAnswer,
  OwnDeviceAnswer,
  PastCallAnswer,
  Person,
  SettingsAnswer,
  SignInAnswer,
  SituationAnswer,
} from './generated';
import type {
  ChannelFacts,
  ChannelPage,
  ChatMessage,
  FoundChannel,
  Reaction as ReactionItem,
  ConversationDetails,
  ConversationPage,
  ConversationSummary,
  Member,
  MessageChanges,
  MessagePage,
  GuestAdmission,
  GuestLink,
  GuestLinkInfo,
  Huddle,
  NewAddress,
  NewWebhook,
  Webhook,
  WebhookList,
} from './types';

/** Checks at run time that answers which change the state of the client have the shape of the
 * published description. Generated types alone check nothing. Fields that this version does not
 * know are welcome: the server may add some. */

/** A state that this version does not know is welcome too: a newer server may add one. The client
 * treats it as "nothing to do" instead of refusing the whole answer. */
const isState = (value: unknown): value is CallState =>
  typeof value === 'string' && value.length > 0 && value.length <= 32;

export const isObject = (value: unknown): value is Record<string, unknown> =>
  typeof value === 'object' && value !== null && !Array.isArray(value);

const isId = (value: unknown) =>
  typeof value === 'string' && value.length > 0 && value.length <= 64;

export const isCounter = (value: unknown): value is number =>
  typeof value === 'number' && Number.isSafeInteger(value) && value >= 0;

const isOneOf = (value: unknown, known: readonly unknown[]) => known.includes(value);

const isTextOrNull = (value: unknown) =>
  value === null || value === undefined || typeof value === 'string';

/** Servers before 0.5 have no pictures. */
export function isPerson(value: unknown): value is Person {
  return (
    isObject(value) &&
    isId(value.id) &&
    typeof value.displayName === 'string' &&
    typeof value.loginName === 'string' &&
    isTextOrNull(value.picture)
  );
}

export const isContact = (value: unknown): value is ContactAnswer =>
  isPerson(value) && typeof (value as ContactAnswer).canCall === 'boolean';

export const isOwnDevice = (value: unknown): value is OwnDeviceAnswer =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.name === 'string' &&
  typeof value.current === 'boolean' &&
  typeof value.connected === 'boolean' &&
  typeof value.enrolledAt === 'string' &&
  typeof value.lastContactAt === 'string';

export const isNewCode = (value: unknown): value is OwnCodeAnswer =>
  isObject(value) &&
  typeof value.code === 'string' &&
  typeof value.url === 'string' &&
  isCounter(value.secondsLeft);

/** `{ [name]: [...] }`, where every item fits. */
export const isListOf =
  <N extends string, T>(name: N, fits: (item: unknown) => item is T) =>
  (value: unknown): value is Record<N, T[]> => {
    const items = isObject(value) ? value[name] : null;
    return Array.isArray(items) && items.every(fits);
  };

export const isIdText = (value: unknown): value is string => isId(value);

export function isAccount(value: unknown): value is AccountAnswer {
  if (!isObject(value)) {
    return false;
  }
  const {
    user,
    email,
    emailToConfirm,
    showsPresence,
    removesPhotoLocation,
    notifiesMessages,
    linkPreviews,
    features,
  } = value;
  return (
    isPerson(user) &&
    isTextOrNull(email) &&
    isTextOrNull(emailToConfirm) &&
    typeof showsPresence === 'boolean' &&
    // Servers before 0.5.0 do not know it.
    (removesPhotoLocation === undefined || typeof removesPhotoLocation === 'boolean') &&
    (notifiesMessages === undefined || typeof notifiesMessages === 'boolean') &&
    (linkPreviews === undefined || typeof linkPreviews === 'boolean') &&
    isObject(features) &&
    ['email', 'gravatar', 'presence', 'meetings'].every(
      (name) => typeof features[name] === 'boolean',
    ) &&
    // Servers before 0.4.5 do not know it, nor `messages` before 0.4.8, nor the next two before 0.6.0,
    // nor `linkPreviews` before 0.7.1.
    ['invitations', 'messages', 'createsChannels', 'huddleGuests', 'linkPreviews'].every(
      (name) => features[name] === undefined || typeof features[name] === 'boolean',
    ) &&
    (features.attachments === undefined ||
      features.attachments === null ||
      isAttachmentLimits(features.attachments))
  );
}

const isAttachmentLimits = (value: unknown) =>
  isObject(value) &&
  isCounter(value.maxFileBytes) &&
  isCounter(value.maxPerMessage) &&
  isCounter(value.quotaBytes);

const isSizeOrNull = (value: unknown) => value === null || isCounter(value);

export const isAttachment = (value: unknown): value is AttachmentItem =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.name === 'string' &&
  typeof value.contentType === 'string' &&
  isCounter(value.size) &&
  isSizeOrNull(value.width) &&
  isSizeOrNull(value.height) &&
  typeof value.available === 'boolean' &&
  typeof value.inline === 'boolean';

export const isPictureVersion = (value: unknown): value is { picture: string } =>
  isObject(value) && typeof value.picture === 'string';

export const isLink = (value: unknown): value is { url: string } =>
  isObject(value) && typeof value.url === 'string' && /^https?:\/\//.test(value.url);

/** A link to the meeting of a call for this device. */
export const isJoinLink = (
  value: unknown,
): value is { url: string; alsoElsewhere?: boolean; expiresInSeconds?: number } =>
  isLink(value) &&
  ['undefined', 'boolean'].includes(typeof (value as { alsoElsewhere?: unknown }).alsoElsewhere) &&
  ['undefined', 'number'].includes(
    typeof (value as { expiresInSeconds?: unknown }).expiresInSeconds,
  );

/** A personal link for another browser. */
export const isElsewhereLink = (
  value: unknown,
): value is { url: string; expiresInSeconds: number } =>
  isLink(value) && isCounter((value as { expiresInSeconds?: unknown }).expiresInSeconds);

export function isMeeting(value: unknown): value is Meeting {
  if (!isLink(value)) {
    return false;
  }
  const { startsAt, endsAt, mailedTo } = value as Record<string, unknown>;
  return (
    [startsAt, endsAt].every((time) => time == null || typeof time === 'string') &&
    (mailedTo == null ||
      (Array.isArray(mailedTo) && mailedTo.every((to: unknown) => typeof to === 'string')))
  );
}

export const isSignInWays = (value: unknown): value is { byEmail: boolean } =>
  isObject(value) && typeof value.byEmail === 'boolean';

export const isInvitation = (value: unknown): value is InvitationAnswer =>
  isObject(value) && typeof value.expiresAt === 'string' && isTextOrNull(value.email);

export function isIdentity(value: unknown): value is SignInAnswer {
  if (!isObject(value)) {
    return false;
  }
  const { user, device } = value;
  return isPerson(user) && isObject(device) && isId(device.id) && typeof device.name === 'string';
}

export function isCall(value: unknown): value is CallAnswer {
  if (!isObject(value)) {
    return false;
  }
  const { otherUser, secondsLeft } = value;
  return (
    isId(value.id) &&
    isCounter(value.version) &&
    isOneOf(value.type, ['audio', 'video']) &&
    isOneOf(value.role, ['caller', 'recipient']) &&
    isState(value.state) &&
    typeof value.onThisDevice === 'boolean' &&
    isObject(otherUser) &&
    isId(otherUser.id) &&
    typeof otherUser.displayName === 'string' &&
    (secondsLeft === null || isCounter(secondsLeft)) &&
    // Kinds that a newer server adds count as "other": the client shows no reason for them.
    (value.failure === null || typeof value.failure === 'string') &&
    (value.endReason === null || typeof value.endReason === 'string')
  );
}

const isPastCall = (value: unknown): value is PastCallAnswer => {
  if (!isObject(value)) {
    return false;
  }
  const { otherUser } = value;
  return (
    isId(value.id) &&
    isOneOf(value.type, ['audio', 'video']) &&
    isOneOf(value.role, ['caller', 'recipient']) &&
    isState(value.state) &&
    typeof value.missed === 'boolean' &&
    typeof value.new === 'boolean' &&
    typeof value.startedAt === 'string' &&
    typeof value.canCall === 'boolean' &&
    // `null`: the person has been removed.
    (otherUser === null ||
      (isObject(otherUser) && isId(otherUser.id) && typeof otherUser.displayName === 'string'))
  );
};

export const isHistory = (value: unknown): value is HistoryAnswer =>
  isObject(value) &&
  isCounter(value.revision) &&
  typeof value.more === 'boolean' &&
  isCounter(value.newMissed) &&
  Array.isArray(value.calls) &&
  value.calls.every(isPastCall);

export function isSituation(value: unknown): value is SituationAnswer {
  return (
    isObject(value) &&
    isCounter(value.revision) &&
    isCounter(value.settingsVersion) &&
    (value.current === null || isCall(value.current))
  );
}

export function isAction(value: unknown): value is ActionAnswer {
  return isSituation(value) && isObject(value) && (value.call === null || isCall(value.call));
}

export function isSettings(value: unknown): value is SettingsAnswer {
  return (
    isObject(value) &&
    isCounter(value.version) &&
    isObject(value.settings) &&
    Object.values(value.settings).every((item) => typeof item === 'string')
  );
}

const isWord = (value: unknown): value is string =>
  typeof value === 'string' && value.length > 0 && value.length <= 32;

const isTime = (value: unknown) => typeof value === 'string' && value.length <= 64;

const isTimeOrNull = (value: unknown) => value === null || value === undefined || isTime(value);

/** A message of a kind that this version does not know passes: it is shown as not supported. */
export function isChatMessage(value: unknown): value is ChatMessage {
  return (
    isObject(value) &&
    isId(value.id) &&
    isCounter(value.sequence) &&
    (value.author === null || isPerson(value.author)) &&
    isWord(value.kind) &&
    isTextOrNull(value.text) &&
    isTime(value.createdAt) &&
    isTimeOrNull(value.editedAt) &&
    isTimeOrNull(value.deletedAt) &&
    isCounter(value.changedIn) &&
    isCounter(value.contentRevision) &&
    (value.threadId === null || value.threadId === undefined || isId(value.threadId)) &&
    (value.replies === undefined || isCounter(value.replies)) &&
    isTimeOrNull(value.lastReplyAt) &&
    Array.isArray(value.reactions) &&
    value.reactions.every(isReaction) &&
    (value.attachments === undefined ||
      (Array.isArray(value.attachments) && value.attachments.every(isAttachment))) &&
    (value.app === undefined || value.app === null || isApp(value.app)) &&
    (value.huddle === undefined || value.huddle === null || isHuddleEntry(value.huddle)) &&
    (value.previews === undefined ||
      (Array.isArray(value.previews) && value.previews.every(isLinkPreview)))
  );
}

const isTextOrMissing = (value: unknown) =>
  value === null || value === undefined || typeof value === 'string';

/** Only web addresses: the client links to it. */
const isLinkPreview = (value: unknown): value is LinkPreviewItem =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.url === 'string' &&
  /^https?:\/\//i.test(value.url) &&
  isTextOrMissing(value.site) &&
  isTextOrMissing(value.title) &&
  isTextOrMissing(value.description) &&
  typeof value.image === 'boolean' &&
  (value.imageWidth === undefined || isSizeOrNull(value.imageWidth)) &&
  (value.imageHeight === undefined || isSizeOrNull(value.imageHeight));

const isHuddleEntry = (value: unknown) =>
  isObject(value) &&
  isId(value.id) &&
  isTime(value.startedAt) &&
  isTime(value.endedAt) &&
  isCounter(value.people) &&
  (value.startedBy === null || isPerson(value.startedBy));

/** A state that this version does not know counts as running. */
const isHuddle = (value: unknown) =>
  isObject(value) &&
  isId(value.id) &&
  isWord(value.state) &&
  (value.startedBy === null || isPerson(value.startedBy)) &&
  isTime(value.startedAt) &&
  isTimeOrNull(value.endsAt) &&
  Array.isArray(value.people) &&
  value.people.every(isId) &&
  isCounter(value.count) &&
  (value.guests === undefined || isCounter(value.guests)) &&
  typeof value.youAreIn === 'boolean';

/** Absent from servers before huddles. */
const isHuddleOrNone = (value: unknown) => value === undefined || value === null || isHuddle(value);

export const isHuddleAnswer = (value: unknown): value is Huddle => isHuddle(value);

const isAddress = (value: unknown) => typeof value === 'string' && /^https?:\/\//.test(value);

export const isGuestLink = (value: unknown): value is GuestLink =>
  isObject(value) && isAddress(value.link) && isTime(value.expiresAt);

export const isGuestLinkInfo = (value: unknown): value is GuestLinkInfo =>
  isObject(value) && isTextOrNull(value.title);

export const isGuestAdmission = (value: unknown): value is GuestAdmission =>
  isObject(value) && isAddress(value.link) && isCounter(value.expiresInSeconds);

const isApp = (value: unknown) =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.name === 'string' &&
  typeof value.removed === 'boolean' &&
  isTextOrNull(value.picture);

const isWebhook = (value: unknown): value is Webhook =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.name === 'string' &&
  (value.createdBy === null || isPerson(value.createdBy)) &&
  isTime(value.createdAt) &&
  isTimeOrNull(value.lastUsedAt) &&
  isTextOrNull(value.picture);

export const isWebhookList = (value: unknown): value is WebhookList =>
  isListOf('webhooks', isWebhook)(value) &&
  typeof (value as Record<string, unknown>).ownersCreate === 'boolean';

export const isNewAddress = (value: unknown): value is NewAddress =>
  isObject(value) && typeof value.url === 'string' && typeof value.token === 'string';

export const isNewWebhook = (value: unknown): value is NewWebhook =>
  isObject(value) &&
  isWebhook(value.webhook) &&
  typeof value.url === 'string' &&
  typeof value.token === 'string';

const isReaction = (value: unknown): value is ReactionItem =>
  isObject(value) &&
  typeof value.emoji === 'string' &&
  value.emoji.length > 0 &&
  isCounter(value.count) &&
  typeof value.mine === 'boolean' &&
  Array.isArray(value.users) &&
  value.users.every(isId);

const isChannelFacts = (value: unknown): value is ChannelFacts =>
  isObject(value) &&
  isWord(value.visibility) &&
  isTextOrNull(value.topic) &&
  isTimeOrNull(value.archivedAt) &&
  typeof value.joinsNewUsers === 'boolean';

/** Absent from servers before channels; `null` for other kinds. */
const isChannelOrNone = (value: unknown) =>
  value === undefined || value === null || isChannelFacts(value);

const isFoundChannel = (value: unknown): value is FoundChannel =>
  isObject(value) &&
  isId(value.id) &&
  typeof value.name === 'string' &&
  isChannelFacts(value.channel) &&
  isCounter(value.members) &&
  typeof value.joined === 'boolean';

export const isChannelPage = (value: unknown): value is ChannelPage =>
  isListOf('channels', isFoundChannel)(value) &&
  isTextOrNull((value as Record<string, unknown>).next);

function isConversationSummary(value: unknown): value is ConversationSummary {
  return (
    isObject(value) &&
    isId(value.id) &&
    isWord(value.kind) &&
    isTextOrNull(value.name) &&
    Array.isArray(value.others) &&
    value.others.every(isPerson) &&
    isCounter(value.members) &&
    isWord(value.role) &&
    (value.last === null || isChatMessage(value.last)) &&
    isCounter(value.unread) &&
    isCounter(value.readUpTo) &&
    isCounter(value.version) &&
    isTime(value.activeAt) &&
    isChannelOrNone(value.channel) &&
    isHuddleOrNone(value.activeHuddle) &&
    isWord(value.notify)
  );
}

export const isConversationPage = (value: unknown): value is ConversationPage =>
  isListOf('conversations', isConversationSummary)(value) &&
  isTextOrNull((value as Record<string, unknown>).next);

const isMember = (value: unknown): value is Member =>
  isObject(value) && isPerson(value.user) && isWord(value.role) && isTime(value.joinedAt);

export function isConversationDetails(value: unknown): value is ConversationDetails {
  return (
    isObject(value) &&
    isId(value.id) &&
    isWord(value.kind) &&
    isTextOrNull(value.name) &&
    isWord(value.history) &&
    isWord(value.role) &&
    Array.isArray(value.members) &&
    value.members.every(isMember) &&
    isCounter(value.visibleAfter) &&
    isCounter(value.readUpTo) &&
    isCounter(value.lastSequence) &&
    isCounter(value.version) &&
    isTime(value.createdAt) &&
    isChannelOrNone(value.channel) &&
    isHuddleOrNone(value.activeHuddle) &&
    isWord(value.notify)
  );
}

export const isMessagePage = (value: unknown): value is MessagePage =>
  isListOf('messages', isChatMessage)(value) &&
  typeof (value as Record<string, unknown>).position === 'string' &&
  typeof (value as Record<string, unknown>).complete === 'boolean';

export const isReplyPage = (value: unknown): value is MessagePage & { root: ChatMessage } =>
  isMessagePage(value) && isChatMessage((value as unknown as Record<string, unknown>).root);

export const isMessageChanges = (value: unknown): value is MessageChanges =>
  isListOf('messages', isChatMessage)(value) &&
  typeof (value as Record<string, unknown>).position === 'string' &&
  typeof (value as Record<string, unknown>).hasMore === 'boolean' &&
  typeof (value as Record<string, unknown>).reset === 'boolean' &&
  isCounter((value as Record<string, unknown>).visibleAfter);

/** Who is typing where: from the event stream. */
export interface Typing {
  conversation: string;
  user: string;
  thread: string | null;
}

/** From the event `conversations`: the conversations that have changed; `null` when it names none, so all may have. */
export const changedConversationsIn = (data: string): readonly string[] | null => {
  try {
    const value: unknown = JSON.parse(data);
    return isObject(value) &&
      Array.isArray(value.ids) &&
      value.ids.length > 0 &&
      value.ids.every(isId)
      ? (value.ids as string[])
      : null;
  } catch {
    return null;
  }
};

export const isTyping = (value: unknown): value is Typing =>
  isObject(value) &&
  isId(value.conversation) &&
  isId(value.user) &&
  (value.thread === null || isId(value.thread));
