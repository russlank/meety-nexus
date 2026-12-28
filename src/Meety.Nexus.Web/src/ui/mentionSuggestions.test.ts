import { expect, test } from 'vitest';
import { mentionSuggester } from './mentionSuggestions';

const member = (id: string, loginName: string, displayName: string, removed = false) => ({
  user: { id, loginName, displayName, removed },
});
const members = [
  member('a', 'alice', 'Alice Ahl'),
  member('b', 'bob', 'Bob Berg'),
  member('c', 'carol', 'Carol Ahlberg', true),
];

test('others are suggested by their login name or a word of their name', () => {
  const suggest = mentionSuggester(members, 'a', false);
  expect(suggest('b').map(({ name }) => name)).toEqual(['bob']);
  expect(suggest('ber').map(({ name }) => name)).toEqual(['bob']);
  expect(suggest('al')).toEqual([]); // The own user, and a removed one.
});

test('a channel also offers everybody', () => {
  expect(mentionSuggester(members, 'a', true)('h').map(({ name }) => name)).toEqual(['here']);
});
