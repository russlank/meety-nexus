import { fireEvent, render, screen } from '@testing-library/react';
import type { TimelineState } from '../app';
import { TimelineView, type TimelineActions } from './Conversation';

const timeline: TimelineState = {
  messages: [],
  loaded: true,
  older: false,
  outbox: [],
  gone: false,
  typing: [],
  files: [],
  editFiles: [],
};

const element = (
  closed?: string,
  draft = { key: 'a', text: '' },
  onDraft: (text: string) => void = () => undefined,
) => (
  <TimelineView
    label="Ada"
    header={null}
    timeline={timeline}
    me="me"
    names={new Map()}
    connected
    placeholder="Message Ada"
    closed={closed}
    actions={{ fileUrl: () => '', draft, onDraft } as unknown as TimelineActions}
  />
);

const view = (closed?: string) => render(element(closed));

test('a conversation that cannot be written in says why instead of offering a composer', () => {
  view('This account was removed.');
  expect(screen.getByRole('status').textContent).toBe('This account was removed.');
  expect(screen.queryByRole('textbox')).toBeNull();
});

test('otherwise the composer is there', () => {
  view();
  expect(screen.getByRole('textbox', { name: 'New message' })).toBeTruthy();
});

test('each conversation keeps its own unsent text', () => {
  const drafts = new Map<string, string>();
  const of = (key: string) =>
    element(undefined, { key, text: drafts.get(key) ?? '' }, (text: string) =>
      drafts.set(key, text),
    );
  const { rerender } = render(of('a'));
  const field = screen.getByRole('textbox', { name: 'New message' });
  fireEvent.change(field, { target: { value: 'only for A' } });
  rerender(of('b'));
  expect(field).toHaveValue(''); // Never sent to B by mistake.
  rerender(of('a'));
  expect(field).toHaveValue('only for A');
});
