import { whenText } from './texts';

const now = new Date(2026, 11, 12, 15, 0);
const at = (...parts: [number, number, number, number, number]) => new Date(...parts).toISOString();
const clock = (time: string) =>
  new Date(time).toLocaleTimeString(undefined, { timeStyle: 'short' });

test('calls of today show the time, older ones the day as well', () => {
  const today = at(2026, 11, 12, 0, 5);
  const yesterday = at(2026, 11, 11, 23, 55);
  const earlier = at(2026, 11, 8, 10, 42);
  const lastYear = at(2025, 11, 8, 10, 42);
  expect(whenText(today, now)).toBe(clock(today));
  expect(whenText(yesterday, now)).toBe(`Yesterday, ${clock(yesterday)}`);
  expect(whenText(earlier, now)).toMatch(new RegExp(`^\\D*8\\D*, ${clock(earlier)}$`));
  expect(whenText(earlier, now)).not.toContain('2026');
  expect(whenText(lastYear, now)).toContain('2025');
});
