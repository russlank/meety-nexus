import { Api } from './api';

describe('a replaced token', () => {
  it('is sent from then on, and the program learns it once', async () => {
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValueOnce(
        Response.json({ byEmail: true }, { headers: { 'Nexus-Token': 'new' } }),
      )
      .mockResolvedValue(Response.json({ byEmail: true }, { headers: { 'Nexus-Token': 'new' } }));
    const onToken = vi.fn();
    const api = new Api({ fetch, token: 'old', onToken });
    await api.signInByEmail();
    await api.signInByEmail();
    const sent = fetch.mock.calls.map(
      ([, init]) => (init?.headers as Record<string, string>).Authorization,
    );
    expect(sent).toEqual(['Bearer old', 'Bearer new']);
    expect(onToken.mock.calls).toEqual([['new']]);
  });

  it('means nothing to a browser, which has its cookie', async () => {
    const onToken = vi.fn();
    const fetch = vi
      .fn<typeof globalThis.fetch>()
      .mockResolvedValue(Response.json({ byEmail: true }, { headers: { 'Nexus-Token': 'new' } }));
    await new Api({ fetch, onToken }).signInByEmail();
    expect(onToken).not.toHaveBeenCalled();
  });
});
