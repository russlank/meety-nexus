import type {
  AccountAnswer,
  AppItem,
  AttachmentItem,
  CallAnswer,
  CallState,
  ChannelItem,
  ChannelSummaryItem,
  ConversationAnswer,
  ConversationItem,
  ConversationKind,
  HuddleEntryItem,
  HuddleItem,
  LinkPreviewItem,
  MessageItem,
  MessageKind,
} from './generated';

/** Servers before 0.5.0 do not say whether they remove the location from photos, and do not; nor do
 * they notify of messages. Servers before 0.7.1 have no link previews. */
export type OwnAccount = Omit<
  AccountAnswer,
  'removesPhotoLocation' | 'notifiesMessages' | 'linkPreviews'
> & {
  removesPhotoLocation?: boolean;
  notifiesMessages?: boolean;
  linkPreviews?: boolean;
};

export type {
  AppItem as App,
  HuddleItem as Huddle,
  HuddleEntryItem as HuddleEntry,
  HuddleNews,
  WebhookItem as Webhook,
  WebhooksAnswer as WebhookList,
  NewWebhookAnswer as NewWebhook,
  NewAddressAnswer as NewAddress,
  AttachmentItem as Attachment,
  ChannelItem as ChannelFacts,
  ChannelSummaryItem as FoundChannel,
  ChannelVisibility,
  NotifyLevel,
  AttachmentsAnswer as AttachmentLimits,
  CallFailure,
  CallRole,
  CallState,
  CallType,
  ContactAnswer as Contact,
  ConversationKind,
  Departure,
  ElsewhereAnswer as ElsewhereLink,
  GuestAdmissionAnswer as GuestAdmission,
  GuestLinkAnswer as GuestLink,
  GuestLinkInfoAnswer as GuestLinkInfo,
  HistoryRule,
  MemberItem as Member,
  MemberRole,
  DeviceAnswer,
  HistoryAnswer as HistoryPage,
  MeetingAnswer as Meeting,
  MeetingRequest as MeetingOrder,
  OwnCodeAnswer as NewCode,
  OwnDeviceAnswer as OwnDevice,
  PastCallAnswer as PastCall,
  ReactionItem as Reaction,
  Person,
  SettingsAnswer,
  SignInAnswer,
  StartRequest as StartOrder,
} from './generated';

export type CallAction = 'ringing' | 'accept' | 'decline' | 'cancel' | 'hang-up';

/** A link to the meeting for this device. */
export interface JoinLink {
  url: string;
  /** The user is in the call on another device already; the link enters with camera, microphone
   * and sound off. */
  alsoElsewhere: boolean;
  /** How long it can be used to enter from now. */
  expiresInSeconds: number;
}

/** What the Client API sends about a call. */
export type CallData = CallAnswer;

/** A call with its deadline on this machine's `performance.now()`, which does not follow changes of
 * the system time. */
export interface Call extends Omit<CallData, 'secondsLeft'> {
  endsAt: number | null;
}

/** What is true now for the user. A higher revision is newer. */
export interface Situation {
  revision: number;
  /** If it is not the one of the known settings, they have to be fetched. */
  settingsVersion: number;
  current: Call | null;
}

export interface ActionResult extends Situation {
  /** The call the action was about, also if it is over. It is not the current state. */
  call: Call | null;
  /** The type of the problem if something else was first. */
  refused: string | null;
}

const final: readonly CallState[] = [
  'busy',
  'unavailable',
  'missed',
  'declined',
  'cancelled',
  'failed',
  'ended',
];

/** A state that a newer server has added counts as still going: the client has nothing to do then. */
export const isOver = (call: { state: CallState }) => final.includes(call.state);

/** A kind that this version does not know is welcome: a newer server may add one, and the client shows it as not
 * supported instead of refusing the whole answer. */
type Open<T extends string> = T | (string & Record<never, never>);

/** A message in a conversation. Servers before files have no `attachments`, those before webhooks no
 * `app`, those before link previews no `previews`. */
export interface ChatMessage extends Omit<
  MessageItem,
  'kind' | 'attachments' | 'app' | 'huddle' | 'previews'
> {
  kind: Open<MessageKind>;
  /** Of the web addresses in the text, fetched by the server. */
  previews?: LinkPreviewItem[];
  attachments?: AttachmentItem[];
  /** The program that posted it through a webhook; then `author` is `null`. */
  app?: AppItem | null;
  /** For the kind `huddle`: the huddle that has ended. */
  huddle?: HuddleEntryItem | null;
}

/** A line in the list of conversations. Servers before channels have no `channel`, those before
 * huddles no `activeHuddle`. */
export interface ConversationSummary extends Omit<
  ConversationItem,
  'kind' | 'last' | 'channel' | 'activeHuddle'
> {
  kind: Open<ConversationKind>;
  last: ChatMessage | null;
  channel?: ChannelItem | null;
  activeHuddle?: HuddleItem | null;
}

/** A conversation with all its members. Servers before channels have no `channel`, those before
 * huddles no `activeHuddle`. */
export interface ConversationDetails extends Omit<
  ConversationAnswer,
  'kind' | 'channel' | 'activeHuddle'
> {
  kind: Open<ConversationKind>;
  channel?: ChannelItem | null;
  activeHuddle?: HuddleItem | null;
}

/** Channels by name, a page at a time. */
export interface ChannelPage {
  channels: ChannelSummaryItem[];
  /** For the next page; `null` on the last one. */
  next: string | null;
}

export interface ConversationPage {
  conversations: ConversationSummary[];
  /** For the next page; `null` on the last one. */
  next: string | null;
}

/** History or replies, oldest first. `complete`: no older ones. `position`: ask for the changes after it. */
export interface MessagePage {
  messages: ChatMessage[];
  complete: boolean;
  position: string;
  /** For a thread: the message it answers, as it is now. It is in no page. */
  root?: ChatMessage;
}

/** What changed after a position: messages of the conversation and replies, in the order of the changes. */
export interface MessageChanges {
  messages: ChatMessage[];
  position: string;
  /** Ask again from `position` at once. */
  hasMore: boolean;
  /** The view is another one: load the newest page again. */
  reset: boolean;
  visibleAfter: number;
}
