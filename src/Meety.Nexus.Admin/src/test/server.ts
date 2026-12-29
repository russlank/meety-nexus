import type {
  AuditEntry,
  ChannelInfo,
  InvitationInfo,
  Status,
  UserInfo,
  WebhookInfo,
  HuddleInfo,
} from '../api';
import type { JobInfo } from '../api/generated';

export interface Asked {
  method: string;
  path: string;
  byPerson: boolean;
  content: unknown;
}

export const status: Status = {
  server: {
    version: '0.1.0',
    commit: 'abc1234',
    startedAt: '2026-12-11T08:00:00Z',
    ready: true,
    processorPercent: null,
    memoryBytes: 150_000_000,
    memoryLimitBytes: 512_000_000,
    openStreams: 3,
  },
  database: {
    answerMilliseconds: 0.4,
    version: '18.7',
    sizeBytes: 9_000_000,
    connections: 4,
    maxConnections: 100,
    checkedAt: '2026-12-11T09:00:00Z',
  },
  accounts: {
    users: 5,
    disabledUsers: 1,
    devices: 7,
    connectedDevices: 2,
    removedUsers: 0,
    devicesOnOlderKeys: 0,
  },
  calls: {
    current: [
      {
        id: '0199aabb',
        caller: 'Alice Ahl',
        recipient: 'Bob Berg',
        type: 'video',
        state: 'ready',
        startedAt: '2026-12-11T08:55:00Z',
      },
    ],
    currentCount: 1,
    lastDay: [{ outcome: 'ended', count: 4 }],
    lastWeek: [
      { outcome: 'declined', count: 2 },
      { outcome: 'ended', count: 9 },
    ],
  },
  meety: {
    reachable: true,
    integrationApi: true,
    version: '0.4.2',
    updateTo: null,
    checkedAt: '2026-12-11T09:00:00Z',
    lastRequest: null,
  },
  mail: { on: true, lastSentAt: '2026-12-11T08:30:00Z', lastFailure: null },
  conversations: { groups: 3, direct: 5, groupsWithoutOwner: 0, withoutMembers: 0, channels: 0 },
};

export const alice: UserInfo = {
  id: '11111111-0000-0000-0000-000000000000',
  loginName: 'alice',
  displayName: 'Alice Ahl',
  disabled: false,
  createdAt: '2026-12-01T08:00:00Z',
  devices: 1,
  connected: 1,
  codeExpiresAt: null,
  email: null,
  picture: 'v1',
};

export const record = (id: number): AuditEntry => ({
  id,
  at: '2026-12-11T08:00:00Z',
  action: 'createCode',
  succeeded: true,
  local: false,
  administratorId: '22222222-0000-0000-0000-000000000000',
  administratorName: 'root',
  userId: alice.id,
  userName: 'alice',
  subjectId: null,
  subjectName: null,
  count: null,
});

/** Answers like Nexus, or like a test wants it. */
export class Server {
  signedIn = false;
  away = false;
  withoutDatabase = false;
  /** The password was entered recently. */
  confirmed = true;
  /** Files set aside in the store. */
  setAside = 0;
  verifying: JobInfo | null = null;
  /** How long a session lasts without a person. */
  minutes = 30;
  ends = 0;
  status: Status = status;
  user: UserInfo = alice;
  newUsersRemovePhotoLocation = true;
  linkPreviews = true;
  linkPreviewsAllowed = false;
  invitations: InvitationInfo[] = [];
  channels: ChannelInfo[] = [];
  webhooks: WebhookInfo[] = [];
  huddles: HuddleInfo[] = [];
  mail = true;
  readonly asked: Asked[] = [];

  readonly fetch: typeof fetch = async (input, init) => {
    const path = String(input).replace('/admin/v1/', '');
    const method = init?.method ?? 'GET';
    const byPerson = new Headers(init?.headers).has('Nexus-By-Person');
    const content: unknown = init?.body ? JSON.parse(String(init.body)) : undefined;
    this.asked.push({ method, path, byPerson, content });
    if (this.away) {
      throw new TypeError('Failed to fetch');
    }
    if (this.withoutDatabase) {
      return Response.json(
        { type: 'urn:meety-nexus:unavailable', title: 'Not available at the moment. Try again.' },
        { status: 503 },
      );
    }
    const [status, body] = this.#answer(method, path, content as Record<string, string>);
    if (this.signedIn && (byPerson || status === 201)) {
      this.ends = Math.max(this.ends, Date.now() + this.minutes * 60_000);
    }
    return new Response(body === undefined ? null : JSON.stringify(body), {
      status,
      headers: {
        Date: new Date().toUTCString(),
        ...(this.signedIn && { 'Nexus-Session-Ends': new Date(this.ends).toISOString() }),
      },
    });
  };

  settings = () => ({
    newUsersRemovePhotoLocation: this.newUsersRemovePhotoLocation,
    linkPreviews: this.linkPreviews,
    linkPreviewsAllowed: this.linkPreviewsAllowed,
    linkPreviewDays: 30,
  });

  count(method: string, path: string) {
    return this.asked.filter((asked) => asked.method === method && asked.path === path).length;
  }

  #answer(method: string, path: string, content?: Record<string, string>): [number, unknown?] {
    const problem = (status: number, kind: string, title: string): [number, unknown] => [
      status,
      { type: `urn:meety-nexus:${kind}`, title },
    ];
    const start = (right: boolean, kind: string, title: string): [number, unknown] => {
      if (!right) {
        return problem(400, kind, title);
      }
      this.signedIn = true;
      this.ends = Date.now() + this.minutes * 60_000;
      return [201, { name: 'root' }];
    };
    const request = `${method} ${path}`;
    if (request === 'POST session') {
      return start(content?.password === 'right', 'wrong-password', 'Name or password is wrong.');
    }
    if (request === 'POST setup') {
      return start(content?.code === 'good', 'code-not-valid', 'This link is not valid.');
    }
    if (!this.signedIn || Date.now() >= this.ends) {
      this.signedIn = false;
      return problem(401, 'sign-in-required', 'Sign in first.');
    }
    if (request === 'POST session/confirmation') {
      this.confirmed = content?.password === 'right';
      return this.confirmed ? [204] : problem(400, 'wrong-password', 'The password is wrong.');
    }
    if (
      !this.confirmed &&
      ((method !== 'GET' && path.startsWith('recovery')) ||
        request === 'POST files/quarantine/empty' ||
        (request === 'POST files/sweep' && String(content?.dryRun) === 'false') ||
        path === 'me/password' ||
        (method === 'PATCH' && content?.email !== undefined) ||
        request === 'POST invitations' ||
        (method === 'DELETE' && path.startsWith('channels/')) ||
        request === `DELETE users/${alice.id}`)
    ) {
      return problem(403, 'confirmation-required', 'Enter your password again.');
    }
    const url = new URL(path, 'http://nexus.test/');
    const channel = this.channels.find(({ id }) => url.pathname.startsWith(`/channels/${id}`));
    if (channel && url.pathname === `/channels/${channel.id}`) {
      if (method === 'DELETE') {
        this.channels = this.channels.filter(({ id }) => id !== channel.id);
        return [204];
      }
      if (method === 'PATCH') {
        const archived = content?.archived as unknown as boolean | undefined;
        Object.assign(channel, {
          ...(content?.name !== undefined && { name: content.name }),
          ...(content?.topic !== undefined && { topic: content.topic || null }),
          ...(archived !== undefined && { archivedAt: archived ? '2026-12-18T09:00:00Z' : null }),
        });
      }
      return [200, channel];
    }
    if (channel && method === 'POST' && url.pathname === `/channels/${channel.id}/webhooks`) {
      const webhook: WebhookInfo = {
        id: `55555555-0000-0000-0000-00000000000${this.webhooks.length}`,
        channelId: channel.id,
        channelName: channel.name,
        name: String(content?.name),
        createdBy: null,
        createdByName: null,
        createdAt: '2026-12-18T09:00:00Z',
        lastUsedAt: null,
        olderKey: false,
      };
      this.webhooks = [...this.webhooks, webhook];
      return [
        201,
        { webhook, url: `https://nexus.test/hooks/${'t'.repeat(64)}`, token: 't'.repeat(64) },
      ];
    }
    const huddle = this.huddles.find(({ id }) => url.pathname === `/huddles/${id}/end`);
    if (huddle && method === 'POST') {
      this.huddles = this.huddles.filter(({ id }) => id !== huddle.id);
      return [204];
    }
    const webhook = this.webhooks.find(({ id }) => url.pathname === `/webhooks/${id}`);
    if (webhook && method === 'PATCH') {
      webhook.name = String(content?.name);
      return [204];
    }
    const replacing = this.webhooks.find(({ id }) => url.pathname === `/webhooks/${id}/token`);
    if (replacing && method === 'POST') {
      return [200, { url: `https://nexus.test/hooks/${'n'.repeat(64)}`, token: 'n'.repeat(64) }];
    }
    if (webhook && method === 'DELETE') {
      this.webhooks = this.webhooks.filter(({ id }) => id !== webhook.id);
      return [204];
    }
    if (
      channel &&
      method === 'PUT' &&
      url.pathname === `/channels/${channel.id}/owners/${alice.id}`
    ) {
      channel.owners += 1;
      return [200, channel];
    }
    switch (`${method} ${url.pathname}`) {
      case 'GET /session':
        return [200, { name: 'root' }];
      case 'DELETE /session':
        this.signedIn = false;
        return [204];
      case 'PUT /me/password':
        return [204];
      case 'GET /status':
        return [200, this.status];
      case 'GET /users':
        return [200, { users: url.searchParams.get('after') ? [] : [this.user], more: false }];
      case 'GET /settings':
        return [200, this.settings()];
      case 'PUT /settings':
        if (content?.newUsersRemovePhotoLocation !== undefined) {
          this.newUsersRemovePhotoLocation = String(content.newUsersRemovePhotoLocation) === 'true';
        }
        if (content?.linkPreviews !== undefined) {
          this.linkPreviews = String(content.linkPreviews) === 'true';
        }
        return [200, this.settings()];
      case `GET /users/${alice.id}`:
        return [200, this.user];
      case `PATCH /users/${alice.id}`:
        this.user = { ...this.user, ...content };
        return [200, this.user];
      case `DELETE /users/${alice.id}/picture`:
        this.user = { ...this.user, picture: null };
        return [204];
      case 'GET /channels':
        return [200, { channels: this.channels, next: null }];
      case 'GET /huddles':
        return [200, { huddles: this.huddles }];
      case 'GET /webhooks':
        return [200, { webhooks: this.webhooks, next: null }];
      case 'POST /channels': {
        const channel: ChannelInfo = {
          id: `44444444-0000-0000-0000-00000000000${this.channels.length}`,
          name: String(content?.name).replace(/^#/, ''),
          visibility: content?.visibility === 'private' ? 'private' : 'public',
          topic: content?.topic || null,
          archivedAt: null,
          joinsNewUsers: String(content?.joinsNewUsers) === 'true',
          members: 1,
          owners: 1,
          createdAt: '2026-12-18T09:00:00Z',
          activeAt: '2026-12-18T09:00:00Z',
        };
        this.channels = [...this.channels, channel];
        return [201, channel];
      }
      case 'GET /invitations':
        return [
          200,
          { invitations: this.invitations, defaultHours: 72, longestHours: 720, mail: this.mail },
        ];
      case 'POST /invitations': {
        const invitation: InvitationInfo = {
          id: `33333333-0000-0000-0000-00000000000${this.invitations.length}`,
          state: 'open',
          createdAt: new Date().toISOString(),
          expiresAt: content?.expiresAt ?? '2026-12-14T09:00:00Z',
          email: content?.email ?? null,
          note: content?.note ?? null,
          usedAt: null,
          userId: null,
          loginName: null,
          withdrawnAt: null,
        };
        this.invitations = [invitation, ...this.invitations];
        return [
          201,
          {
            invitation,
            code: 'WXYZ-1234-5678',
            url: 'https://nexus.test/#invite=WXYZ-1234-5678',
            qrCode: 'data:image/png;base64,iVBORw0KGgo=',
          },
        ];
      }
      case 'POST /mail/test':
        return [200, { failure: 'signInRefused' }];
      case `DELETE /users/${alice.id}`:
        return [204];
      case `POST /users/${alice.id}/code`: {
        const expiresAt = '2026-12-12T09:00:00Z';
        this.user = { ...this.user, codeExpiresAt: expiresAt };
        return [201, { code: 'ABCD-EFGH', url: 'https://nexus.test/#code=ABCD-EFGH', expiresAt }];
      }
      case `GET /users/${alice.id}/devices`:
        return [
          200,
          {
            devices: [
              {
                id: 'd1',
                name: 'Laptop',
                enrolledAt: '2026-12-01T08:00:00Z',
                lastContactAt: '2026-12-11T08:00:00Z',
                connected: true,
              },
            ],
          },
        ];
      case 'GET /audit': {
        const before = url.searchParams.get('before');
        return [200, { records: [record(before ? 1 : 2)], more: !before }];
      }
      case 'GET /recovery/cleanup':
        return [
          200,
          {
            before: '2026-12-11T08:00:00Z',
            calls: 2,
            meetingsReady: 1,
            codes: 0,
            sessions: 0,
            requests: 2,
          },
        ];
      case 'GET /files':
        return [
          200,
          {
            enabled: true,
            available: true,
            problem: null,
            space: { freeBytes: 40e9, totalBytes: 100e9 },
            states: [
              { state: 'ready', count: 12, bytes: 3_400_000 },
              { state: 'lost', count: 1, bytes: 2000 },
            ],
            unchecked: 0,
            oldestCheckAt: '2026-12-21T08:00:00Z',
            quarantine: { count: this.setAside, bytes: this.setAside * 1000, oldestAt: null },
            sweep: { pausedSince: '2026-12-22T08:00:00Z', sweptAt: null, last: null },
            topUsers: [
              {
                userId: alice.id,
                loginName: 'alice',
                displayName: 'Alice',
                files: 12,
                bytes: 3_400_000,
              },
            ],
            settings: {
              maxFileBytes: 26_214_400,
              quotaPerUserBytes: 2_147_483_648,
              graceHours: 24,
              quarantineDays: 30,
              verifyDays: 7,
            },
          },
        ];
      case 'POST /files/verify': {
        // Runs until it is asked about once.
        const lostOnly = String(content?.lostOnly) === 'true';
        this.verifying = job('verifyFiles', 'done', {
          verify: { checked: lostOnly ? 1 : 13, lost: 0, found: lostOnly ? 1 : 0 },
        });
        return [202, { ...this.verifying, state: 'running', verify: null }];
      }
      case 'GET /jobs/verify':
        return [200, this.verifying];
      case 'POST /files/sweep': {
        const many = {
          listed: 40,
          orphans: 30,
          moved: 0,
          tripped: String(content?.force) !== 'true',
        };
        if (String(content?.dryRun) === 'false' && String(content?.force) === 'true') {
          this.setAside = 30;
          return [
            202,
            job('sweepFiles', 'done', { sweep: { ...many, moved: 30, tripped: false } }),
          ];
        }
        return [202, job('sweepFiles', 'done', { sweep: many })];
      }
      case 'POST /files/quarantine/restore': {
        const restored = this.setAside;
        this.setAside = 0;
        return [200, { restored, found: 0 }];
      }
      case 'POST /recovery/revoke-all':
        return [200, { users: 5, devices: 7 }];
      default:
        if (method === 'DELETE' && url.pathname.startsWith('/invitations/')) {
          const id = url.pathname.split('/')[2];
          this.invitations = this.invitations.map((invitation) =>
            invitation.id === id
              ? { ...invitation, state: 'withdrawn', withdrawnAt: new Date().toISOString() }
              : invitation,
          );
          return [204];
        }
        return [500];
    }
  }
}

const job = (
  kind: JobInfo['kind'],
  state: JobInfo['state'],
  outcome: Partial<JobInfo>,
): JobInfo => ({
  id: kind === 'verifyFiles' ? 'verify' : 'sweep',
  kind,
  state,
  processed: 13,
  startedAt: '2026-12-11T09:00:00Z',
  endedAt: state === 'running' ? null : '2026-12-11T09:00:01Z',
  ...outcome,
});
