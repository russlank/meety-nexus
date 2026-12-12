import { initials } from './initials';

test('initials take letters only', () => {
  expect(initials('Alice Berg')).toBe('AB');
  expect(initials('Russlan (2)')).toBe('R');
  expect(initials('(Team) Ops desk')).toBe('TO');
  expect(initials('élodie')).toBe('É');
  expect(initials('42')).toBe('?');
});
