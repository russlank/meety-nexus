import { expect, test, vi } from 'vitest';
import { takeShared } from './share';

const take = (search: string) => {
  const replaceState = vi.fn();
  const shared = takeShared({ search, hash: '', pathname: '/' }, { replaceState });
  return { shared, cleaned: replaceState.mock.calls.length > 0 };
};

test('a shared page becomes its title and address, and the address of the app is cleaned', () => {
  expect(take('?title=Big%20news&url=https%3A%2F%2Fnews.example%2Fa')).toEqual({
    shared: 'Big news\nhttps://news.example/a',
    cleaned: true,
  });
});

test('an address already in the text and a title that repeats it come once', () => {
  expect(
    take('?title=Look&text=Look%20https%3A%2F%2Fa.example&url=https%3A%2F%2Fa.example').shared,
  ).toBe('Look https://a.example');
});

test('nothing shared leaves the address as it is', () => {
  expect(take('?mode=x')).toEqual({ shared: null, cleaned: false });
});
