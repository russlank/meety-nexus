import { mentionsMe, notifies } from './mentions';

test.each([
  ['@ada, lunch?', true],
  ['Ask @Ada.', true],
  ['ada@example.com', false],
  ['see /x/@ada', false],
  ['`@ada`', false],
  ['```\n@ada\n```', false],
  ['@adam', false],
  ['@here', false],
])('%s mentions ada outside a channel: %s', (text, expected) => {
  expect(mentionsMe(text, 'ada', false)).toBe(expected);
});

test('@channel and @here mention everybody in a channel', () => {
  expect(mentionsMe('@channel: release', 'ada', true)).toBe(true);
  expect(mentionsMe('@here?', 'ada', true)).toBe(true);
  expect(mentionsMe('#channel', 'ada', true)).toBe(false);
});

test('the level decides; without one, everything notifies', () => {
  expect(notifies(undefined, 'Hi', 'ada', false)).toBe(true);
  expect(notifies('all', 'Hi', 'ada', false)).toBe(true);
  expect(notifies('nothing', '@ada', 'ada', false)).toBe(false);
  expect(notifies('mentions', 'Hi', 'ada', false)).toBe(false);
  expect(notifies('mentions', 'Hi @ada', 'ada', false)).toBe(true);
  expect(notifies('mentions', null, 'ada', false)).toBe(false);
});
