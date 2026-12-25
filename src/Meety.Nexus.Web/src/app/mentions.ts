import type { NotifyLevel } from '../protocol';

/** As the server reads them: `@` beginning a word, then a login name. */
const mention = /(?<![\p{L}\p{N}._@/-])@([A-Za-z0-9][A-Za-z0-9._-]{1,31})(?![A-Za-z0-9._-])/gu;

/** Lines outside code blocks, without inline code. */
function prose(text: string) {
  let inBlock = false;
  return text.split('\n').flatMap((line) => {
    if (line.trimStart().startsWith('```')) {
      inBlock = !inBlock;
      return [];
    }
    return inBlock ? [] : [line.replace(/`[^`]*`/g, ' ')];
  });
}

/** Whether a text mentions the own user: by login name, or in a channel with `@channel` or `@here`. */
export function mentionsMe(text: string, loginName: string, channel: boolean) {
  const me = loginName.toLowerCase();
  return prose(text).some((line) =>
    [...line.matchAll(mention)].some(([, typed = '']) => {
      const name = typed.toLowerCase();
      return (
        name === me ||
        name.replace(/[._-]+$/, '') === me ||
        (channel && (name === 'channel' || name === 'here'))
      );
    }),
  );
}

/** Whether a new message of others is worth a sound or a notice, as the own user chose for the conversation. */
export function notifies(
  level: NotifyLevel | undefined,
  text: string | null,
  loginName: string | null,
  channel: boolean,
) {
  if (level === 'nothing') return false;
  if (level !== 'mentions') return true;
  return !!text && !!loginName && mentionsMe(text, loginName, channel);
}
