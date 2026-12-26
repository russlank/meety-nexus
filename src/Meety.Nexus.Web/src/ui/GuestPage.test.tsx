import { fireEvent, render, screen } from '@testing-library/react';
import { expect, test, vi } from 'vitest';
import { ApiError, guestEntry } from '../app';
import { GuestPage } from './GuestPage';

test('a guest gives a name and enters the meeting of the huddle', async () => {
  const admitGuest = vi.fn(() =>
    Promise.resolve({ link: 'https://meety.example/m/x', expiresInSeconds: 300 }),
  );
  const enter = vi.fn();
  render(
    <GuestPage
      entry={guestEntry(
        { guestLink: () => Promise.resolve({ title: '#design' }), admitGuest },
        't',
      )}
      enter={enter}
    />,
  );
  expect(await screen.findByRole('heading', { name: 'Huddle in #design' })).toBeTruthy();
  const join = screen.getByRole('button', { name: 'Join' }) as HTMLButtonElement;
  expect(join.disabled).toBe(true);
  fireEvent.change(screen.getByLabelText('Your name'), { target: { value: ' Eve ' } });
  fireEvent.click(join);
  await vi.waitFor(() => expect(enter).toHaveBeenCalledWith('https://meety.example/m/x'));
  expect(admitGuest).toHaveBeenCalledWith('t', 'Eve');
});

test('a link that no longer works says so', async () => {
  render(
    <GuestPage
      entry={guestEntry(
        {
          guestLink: () =>
            Promise.reject(new ApiError(404, 'urn:meety-nexus:guest-link-not-valid')),
          admitGuest: vi.fn(),
        },
        't',
      )}
      enter={vi.fn()}
    />,
  );
  expect((await screen.findByRole('alert')).textContent).toBe('This link no longer works.');
});
