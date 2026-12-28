import { useRef, useState } from 'react';
import {
  AddReactionIcon,
  Avatar,
  Button,
  editingKeyDown,
  editingPaste,
  EmojiPicker,
  ErrorMessage,
  IconButton,
  InlineConfirm,
  MessageAction,
  MessageRow,
  LinkPreview,
  MessageText,
  ReactionBar,
  Tag,
  ThreadSummary,
  type ViewedCode,
} from '@meety-labs/ui';
import type { App, Attachment, ChatMessage, DraftFile } from '../app';
import { download } from './download';
import { Icon } from './icons';
import { DraftFileList, KeptFileList, MessageFiles, type FileUrl } from './MessageFiles';
import { PersonAvatar } from './PersonAvatar';
import { clockText, reactionText, repliesText, whenText } from './texts';

/** Where the picture of an app is, if it has one. */
export type AppPicture = (app: App) => string | undefined;

/** As the server allows. */
export const longestMessage = 4000;

/** What is open on a message: its edit form, the question before deleting, or the emoji picker. */
export type MessageMode = 'edit' | 'delete' | 'react';

/** Whose mentions stand out: the own login name, and in a channel `@channel` and `@here`. */
export interface MentionsOf {
  me?: string | undefined;
  channel: boolean;
}

/** One message with its buttons, reactions, thread and the forms to change it. */
export function TimelineMessage({
  message,
  fileUrl,
  previewImageUrl,
  appPicture,
  onOpenCode,
  me,
  continued,
  open,
  onOpen,
  canChange,
  onEdit,
  editFiles,
  onDelete,
  problem,
  names,
  canReact,
  onReact,
  onOpenThread,
  mentions,
  ownsConversation = false,
}: {
  message: ChatMessage;
  fileUrl: FileUrl;
  /** Where the pictures of link previews are; without it, previews show no picture. */
  previewImageUrl?: ((previewId: string) => string) | undefined;
  appPicture: AppPicture;
  /** Opens a code block of the message larger. */
  onOpenCode: (code: ViewedCode) => void;
  me: string;
  continued: boolean;
  open: MessageMode | null;
  onOpen: (mode: MessageMode | null) => void;
  canChange: boolean;
  /** With the IDs of the files the message keeps. */
  onEdit: (text: string, keep: readonly string[]) => void;
  editFiles?: EditFiles | undefined;
  onDelete: () => void;
  problem: string;
  /** Display names of the members, by ID: for who reacted. */
  names: ReadonlyMap<string, string>;
  canReact: boolean;
  onReact: (emoji: string, on: boolean) => void;
  onOpenThread?: (() => void) | undefined;
  mentions?: MentionsOf | undefined;
  /** The own user owns the conversation: they may delete messages of apps. */
  ownsConversation?: boolean;
}) {
  const { author, kind, text, createdAt, editedAt, deletedAt, replies, lastReplyAt, reactions } =
    message;
  const files = message.attachments ?? [];
  const deleted = !!deletedAt;
  const known = kind === 'text';
  const { app } = message;
  const own = !!author && author.id === me;
  const changeable = own && known && !deleted;
  // Owners delete what an app posted, so a leaked address leaves nothing behind.
  const removable = (changeable || (!!app && ownsConversation)) && known && !deleted;
  const name = author?.displayName ?? app?.name ?? 'Former user';
  const replyable = !!onOpenThread && !deleted;
  const reactable = known && !deleted;
  const saved = known && !deleted ? files.filter((file) => file.available) : [];
  const toggle = (emoji: string) =>
    onReact(emoji, !reactions.some((reaction) => reaction.emoji === emoji && reaction.mine));

  return (
    <MessageRow
      author={name}
      avatar={
        author ? (
          <PersonAvatar person={author} size="compact" />
        ) : app ? (
          <Avatar
            name={app.name}
            toneKey={app.id}
            picture={appPicture(app)}
            size="compact"
            shape="square"
          />
        ) : (
          <span className="formeruser" aria-hidden="true" />
        )
      }
      time={clockText(createdAt)}
      dateTime={createdAt}
      continued={continued}
      // The tag belongs beside the name: a continued message has no header, and its note would stand below the text.
      note={
        app ? (
          continued ? undefined : (
            <Tag>{app.removed ? 'Removed app' : 'App'}</Tag>
          )
        ) : editedAt && !deleted ? (
          '(edited)'
        ) : undefined
      }
      actions={
        (open === null || open === 'react') &&
        (replyable || removable || reactable || saved.length > 0) && (
          <>
            {reactable && (
              <MessageAction
                label="Add reaction"
                icon={<AddReactionIcon />}
                disabled={!canReact}
                onClick={() => onOpen(open === 'react' ? null : 'react')}
              />
            )}
            {replyable && (
              <MessageAction
                label="Reply in thread"
                icon={<Icon name="reply" />}
                onClick={onOpenThread}
              />
            )}
            {saved.length > 0 && (
              <MessageAction
                label={saved.length === 1 ? 'Download' : 'Download all'}
                icon={<Icon name="download" />}
                onClick={() =>
                  download(saved.map(({ id, name }) => ({ href: fileUrl(id, false), name })))
                }
              />
            )}
            {changeable && (
              <MessageAction
                label="Edit"
                icon={<Icon name="edit" />}
                disabled={!canChange}
                onClick={() => onOpen('edit')}
              />
            )}
            {removable && (
              <MessageAction
                label="Delete"
                icon={<Icon name="delete" />}
                tone="danger"
                disabled={!canChange}
                onClick={() => onOpen('delete')}
              />
            )}
          </>
        )
      }
      overlay={
        open === 'react' && (
          <EmojiPicker
            onPick={(emoji) => {
              onOpen(null);
              toggle(emoji);
            }}
            onClose={() => onOpen(null)}
          />
        )
      }
      footer={
        <>
          {known && !deleted && (message.previews ?? []).length > 0 && (
            <div className="linkpreviews">
              {(message.previews ?? []).map((preview) => (
                <LinkPreview
                  key={preview.id}
                  href={preview.url}
                  {...(preview.site ? { site: preview.site } : {})}
                  {...(preview.title ? { title: preview.title } : {})}
                  {...(preview.description ? { description: preview.description } : {})}
                  {...(preview.image && previewImageUrl
                    ? {
                        image: previewImageUrl(preview.id),
                        ...(preview.imageWidth && preview.imageHeight
                          ? { imageWidth: preview.imageWidth, imageHeight: preview.imageHeight }
                          : {}),
                      }
                    : {})}
                />
              ))}
            </div>
          )}
          {known && !deleted && (
            <MessageFiles files={files} url={fileUrl} onOpenCode={onOpenCode} />
          )}
          {reactable && (
            <ReactionBar
              reactions={reactions.map(({ emoji, count, mine, users }) => ({
                emoji,
                count,
                mine,
                label: reactionText(
                  emoji,
                  users.map((id) => (id === me ? 'You' : (names.get(id) ?? 'Former member'))),
                  count,
                ),
              }))}
              disabled={!canReact}
              onToggle={toggle}
              onAdd={() => onOpen('react')}
            />
          )}
          {onOpenThread && (replies ?? 0) > 0 && (
            <ThreadSummary
              replies={repliesText(replies ?? 0)}
              last={lastReplyAt ? `Last reply ${whenText(lastReplyAt)}` : undefined}
              onOpen={onOpenThread}
            />
          )}
          {open === 'delete' && (
            <InlineConfirm
              label="Delete message"
              confirmLabel="Delete"
              tone="danger"
              confirmDisabled={!canChange}
              onConfirm={onDelete}
              onCancel={() => onOpen(null)}
            >
              Delete this message for everybody?
            </InlineConfirm>
          )}
          <ErrorMessage>{problem}</ErrorMessage>
        </>
      }
    >
      {open === 'edit' ? (
        <EditForm
          text={text ?? ''}
          files={files}
          fileUrl={fileUrl}
          editFiles={editFiles}
          canSave={canChange}
          onSave={onEdit}
          onCancel={() => onOpen(null)}
        />
      ) : (
        <div className={deleted || !known ? 'gone' : undefined}>
          {deleted ? (
            'This message was deleted.'
          ) : known ? (
            text ? (
              <MessageText
                text={text}
                me={mentions?.me}
                channel={mentions?.channel}
                onOpenCode={onOpenCode}
              />
            ) : null
          ) : (
            'Not supported here.'
          )}
        </div>
      )}
    </MessageRow>
  );
}

/** What an edit can do with the files of a message; missing where the server takes no files. */
export interface EditFiles {
  /** New files, uploaded at once. */
  added: readonly DraftFile[];
  onAttach: (files: File[]) => void;
  onDetach: (key: string) => void;
  onRetry: () => void;
  onLeaveOut: () => void;
}

/** Enter saves, Escape cancels. Files of the message can be removed, and new ones attached. */
function EditForm({
  text,
  files,
  fileUrl,
  editFiles,
  canSave,
  onSave,
  onCancel,
}: {
  text: string;
  files: readonly Attachment[];
  fileUrl: FileUrl;
  editFiles: EditFiles | undefined;
  canSave: boolean;
  onSave: (text: string, keep: readonly string[]) => void;
  onCancel: () => void;
}) {
  const [draft, setDraft] = useState(text);
  const [kept, setKept] = useState(() => files.map(({ id }) => id));
  const picker = useRef<HTMLInputElement>(null);
  const added = editFiles?.added ?? [];
  const uploading = added.some((file) => file.uploaded === null && file.refused === null);
  const anyFile = kept.length > 0 || added.some((file) => file.uploaded !== null);
  const savable = canSave && !uploading && (!!draft.trim() || anyFile);
  const save = () => {
    if (savable) onSave(draft, kept);
  };
  return (
    <form
      className="edit"
      onSubmit={(event) => {
        event.preventDefault();
        save();
      }}
    >
      <textarea
        aria-label="Message"
        value={draft}
        dir="auto"
        maxLength={longestMessage}
        // The user has just asked to change it.
        autoFocus
        onChange={(event) => setDraft(event.target.value)}
        // Formatting shortcuts, lists and links by pasting, as in the composer.
        onPaste={(event) => editingPaste(event, setDraft)}
        onKeyDown={(event) => {
          if (editingKeyDown(event, setDraft)) return;
          if (event.key === 'Escape') onCancel();
          if (event.key === 'Enter' && !event.shiftKey && !event.nativeEvent.isComposing) {
            event.preventDefault();
            save();
          }
        }}
      />
      <KeptFileList
        files={files.filter(({ id }) => kept.includes(id))}
        url={fileUrl}
        onRemove={(id) => setKept((ids) => ids.filter((it) => it !== id))}
      />
      {editFiles && (
        <DraftFileList
          files={added}
          onRemove={editFiles.onDetach}
          onRetry={editFiles.onRetry}
          onLeaveOut={editFiles.onLeaveOut}
        />
      )}
      <span className="actions start">
        {editFiles && (
          <>
            <IconButton
              label="Attach files"
              icon={<Icon name="attach" />}
              onClick={() => picker.current?.click()}
            />
            <input
              ref={picker}
              type="file"
              multiple
              hidden
              tabIndex={-1}
              aria-hidden="true"
              onChange={(event) => {
                const chosen = [...(event.target.files ?? [])];
                if (chosen.length > 0) editFiles.onAttach(chosen);
                event.target.value = ''; // The same file can be chosen again.
              }}
            />
          </>
        )}
        <Button onClick={onCancel}>Cancel</Button>
        <Button type="submit" variant="primary" disabled={!savable}>
          Save
        </Button>
      </span>
    </form>
  );
}
