import { expect, test } from 'vitest';
import { Drafts } from './drafts';

test('each conversation and thread keeps its text until it is sent or the user signs out', () => {
  const drafts = new Drafts();
  const chat = Drafts.key('c1', null);
  const thread = Drafts.key('c1', 'm1');
  drafts.keep(chat, 'for the chat');
  drafts.keep(thread, 'for the thread');
  expect(drafts.text(chat)).toBe('for the chat');
  expect(drafts.text(thread)).toBe('for the thread');
  expect(drafts.text(Drafts.key('c2', null))).toBe('');
  drafts.keep(chat, '   '); // Sent, or emptied.
  expect(drafts.text(chat)).toBe('');
  drafts.forget();
  expect(drafts.text(thread)).toBe('');
});
