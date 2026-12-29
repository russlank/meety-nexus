import { expect, test, type Browser, type Page } from '@playwright/test';
import { randomUUID } from 'node:crypto';

// Takes the pictures of the documentation from a new installation. ci/image-check.sh starts one.
const url = process.env.NEXUS_E2E_URL ?? '';
const [alice = '', bob = '', carla = '', david = ''] = (
  process.env.NEXUS_E2E_PICTURE_CODES ?? ''
).split(' ');
const adminLink = process.env.NEXUS_E2E_ADMIN_LINK ?? '';
const folder = process.env.NEXUS_E2E_PICTURES ?? '';

const take = async (page: Page, name: string) => {
  await page.evaluate(() => document.fonts.ready);
  await page.screenshot({ path: `${folder}/${name}.png`, fullPage: true, animations: 'disabled' });
};
const press = (page: Page, name: string | RegExp) =>
  page.getByRole('button', { name, exact: true }).click();

async function open(browser: Browser, size: { width: number; height: number }, scale = 2) {
  const context = await browser.newContext({
    viewport: size,
    deviceScaleFactor: scale,
    locale: 'en-GB',
    colorScheme: 'light',
    permissions: ['camera', 'microphone', 'notifications'],
  });
  // This browser has no notifications, whatever it is allowed. The pictures show the usual case.
  await context.addInitScript(() =>
    Object.defineProperty(Notification, 'permission', { get: () => 'granted' }),
  );
  return context.newPage();
}

async function signIn(page: Page, code: string, device: string) {
  await page.goto(url);
  await page.getByLabel('Code').fill(code);
  await page.getByLabel('Name of this device').fill(device);
  await press(page, 'Sign in');
  await expect(page.getByText('Connected', { exact: true })).toBeVisible();
}

/** A drawn person as a PNG file: nobody real. */
function portrait(page: Page, back: string, shirt: string, skin: string, hair: string) {
  return png(page, `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="256" height="256">
    <path fill="${back}" d="M0 0h64v64H0z"/><path fill="${shirt}" d="M8 64c0-14 10-20 24-20s24 6 24 20z"/>
    <path fill="${skin}" d="M26 36h12v11a6 6 0 0 1-12 0z"/><circle cx="32" cy="27" r="13" fill="${skin}"/>
    <path fill="${hair}" d="M18 28c-2-12 5-18 14-18s16 6 14 18c-2-6-6-9-10-9-5 3-12 3-18 9z"/></svg>`);
}

/** The logo of an app: code brackets. */
function logo(page: Page) {
  return png(page, `<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" width="256" height="256">
    <path fill="#1e3a5f" d="M0 0h64v64H0z"/><path fill="none" stroke="#7dd3fc" stroke-width="5" stroke-linecap="round"
    stroke-linejoin="round" d="M22 20 10 32l12 12M42 20l12 12-12 12M36 16l-8 32"/></svg>`);
}

/** An SVG drawn as a PNG file. */
async function png(page: Page, svg: string) {
  const base64 = await page.evaluate(async (source) => {
    const image = new Image();
    image.src = `data:image/svg+xml,${encodeURIComponent(source)}`;
    await image.decode();
    const canvas = document.createElement('canvas');
    canvas.width = canvas.height = 256;
    canvas.getContext('2d')?.drawImage(image, 0, 0);
    return canvas.toDataURL('image/png').split(',')[1] ?? '';
  }, svg);
  return Buffer.from(base64, 'base64');
}

/** Somebody who uses a program instead of a browser. */
async function program(code: string) {
  const answer = await fetch(`${url}/api/v1/devices`, {
    method: 'POST',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ code, deviceName: 'Terminal' }),
  });
  const { token, user } = (await answer.json()) as { token: string; user: { id: string } };
  const send = async (method: string, path: string, body?: object) => {
    const sent = await fetch(`${url}/api/v1/${path}`, {
      method,
      headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'application/json' },
      body: body && JSON.stringify(body),
    });
    return (await sent.json()) as { call: { id: string } | null };
  };
  return {
    id: user.id,
    call: async (userId: string, type: string) =>
      (await send('POST', 'calls', { requestId: randomUUID(), userId, type })).call?.id ?? '',
    save: (userId: string) =>
      fetch(`${url}/api/v1/directory/${userId}`, {
        method: 'PUT',
        headers: { Authorization: `Bearer ${token}` },
      }),
    picture: (file: Buffer) =>
      fetch(`${url}/api/v1/account/picture`, {
        method: 'PUT',
        headers: { Authorization: `Bearer ${token}`, 'Content-Type': 'image/png' },
        body: new Uint8Array(file),
      }),
    act: (call: string, action: string) => send('POST', `calls/${call}/${action}`),
    post: (conversation: string, text: string) =>
      send('POST', `conversations/${conversation}/messages`, { requestId: randomUUID(), text }),
  };
}

test('Pictures', async ({ browser }) => {
  test.setTimeout(240_000);
  expect(folder, 'NEXUS_E2E_PICTURES').not.toBe('');

  const computer = await open(browser, { width: 900, height: 640 }, 1.5);
  await computer.goto(url);
  await computer.getByLabel('Code').fill('K7RM-2XWD-9PTA');
  await computer.getByLabel('Name of this device').fill('Laptop');
  await take(computer, 'sign-in');

  const phone = await open(browser, { width: 390, height: 760 });
  await signIn(computer, alice, 'Laptop');
  await signIn(phone, bob, 'Phone');
  const people = [await program(carla), await program(david)] as const;

  // Some people to find again, and calls that are over.
  const find = computer.getByLabel('Find people');
  for (const name of ['Bob', 'Carla', 'David']) {
    await find.fill(name);
    await computer.getByRole('button', { name: new RegExp(`^${name}`) }).first().click();
    await computer.getByRole('button', { name: new RegExp(`^${name}.* in my list`) }).click();
  }
  await find.fill('');
  const self = await computer.evaluate(async () => {
    const answer = await fetch('/api/v1/me');
    return ((await answer.json()) as { user: { id: string } }).user.id;
  });
  // They know each other, and show a picture.
  await people[0].picture(await portrait(phone, '#f3d9c4', '#b4532a', '#c98d62', '#2b1d16'));
  await people[0].save(self);
  await phone.getByLabel('Find people').fill('Alice');
  await phone.getByRole('button', { name: /^Alice/ }).first().click();
  await phone.getByRole('button', { name: /^Alice.* in my list/ }).click();
  await phone.getByRole('navigation').getByRole('button', { name: 'Settings' }).click();
  await phone.getByLabel('Picture file').setInputFiles({
    name: 'bob.png',
    mimeType: 'image/png',
    buffer: await portrait(phone, '#cfe3f5', '#2f5d8a', '#f1c7a5', '#8a5a2b'),
  });
  await expect(phone.getByRole('button', { name: 'Remove picture' })).toBeVisible();
  await phone.getByRole('navigation').getByRole('button', { name: 'Contacts' }).click();
  await computer.getByRole('navigation').getByRole('button', { name: 'Settings' }).click();
  await computer.getByLabel('Picture file').setInputFiles({
    name: 'alice.png',
    mimeType: 'image/png',
    buffer: await portrait(computer, '#d9efe6', '#0f766e', '#e7b48f', '#3a2417'),
  });
  await expect(computer.getByRole('button', { name: 'Remove picture' })).toBeVisible();
  await expect(computer.getByLabel('Notify me about calls on this device')).toBeVisible();
  await computer.getByText('How calls reach you').click();
  await expect(computer.getByText(/only from the Home Screen/)).toBeVisible();
  // All of it, from the picture to the apps: the window grows by what its scrolled part hides.
  const hidden = await computer.evaluate(() =>
    Math.max(0, ...[...document.querySelectorAll('*')].map((element) => element.scrollHeight - element.clientHeight)),
  );
  await computer.setViewportSize({ width: 900, height: 640 + hidden });
  await take(computer, 'settings');
  await computer.setViewportSize({ width: 900, height: 640 });
  await computer.getByRole('navigation').getByRole('button', { name: 'Contacts' }).click();

  await people[0].call(self, 'video');
  await press(computer, 'Decline');
  await press(computer, 'Close');
  const call = await people[1].call(self, 'audio');
  await expect(computer.getByRole('heading', { name: 'David Kim' })).toBeVisible();
  await people[1].act(call, 'cancel');
  await press(computer, 'Close');
  await computer.getByRole('button', { name: /^Carla/ }).first().click();
  await expect(computer.getByRole('button', { name: 'Bob Lindqvist', exact: true })).toContainText(
    'Connected',
  );
  await computer.waitForTimeout(500);
  await take(computer, 'start');

  await press(computer, 'New meeting');
  await expect(computer.getByText('The meeting is ready')).toBeVisible();
  await take(computer, 'new-meeting');
  await press(computer, 'Close');

  // Bob is called, and answers.
  await find.fill('Bob');
  await computer.getByRole('button', { name: /^Video call to Bob/ }).first().click();
  await expect(computer.getByText('Ringing…')).toBeVisible();
  await take(computer, 'calling');
  await take(phone, 'incoming-phone');
  await press(phone, 'Accept');
  await expect(computer.getByRole('link', { name: 'Open meeting' })).toBeVisible();
  await take(computer, 'ready');

  // Nexus Admin, while the call goes on.
  const admin = await open(browser, { width: 1000, height: 640 }, 1.5);
  await admin.goto(adminLink);
  await admin.getByLabel('Password', { exact: true }).fill('only for the pictures');
  await admin.getByLabel('Password again').fill('only for the pictures');
  await take(admin, 'admin-setup');
  await press(admin, 'Save and sign in');
  await expect(admin.getByRole('cell', { name: 'Alice Berg' })).toBeVisible();
  await take(admin, 'admin-overview');
  const pages = admin.getByRole('navigation');
  await pages.getByRole('link', { name: 'Users' }).click();
  await expect(admin.getByText('Emma Novak')).toBeVisible();
  await take(admin, 'admin-users');
  await admin.getByRole('link', { name: 'emma', exact: true }).click();
  await press(admin, 'Create code');
  await expect(admin.getByText(/^\w{4}-\w{4}-\w{4}-\w{4}$/)).toBeVisible();
  await take(admin, 'admin-code');
  await admin.goBack();
  await admin.getByRole('link', { name: 'alice', exact: true }).click();
  await expect(admin.getByRole('cell', { name: 'Connected', exact: true })).toBeVisible();
  await take(admin, 'admin-user');
  await pages.getByRole('link', { name: 'Audit records' }).click();
  await expect(admin.getByRole('cell', { name: 'Create code' }).first()).toBeVisible();
  await take(admin, 'admin-audit');
  await pages.getByRole('link', { name: 'Recovery' }).click();
  await expect(admin.getByText(/Nothing is left|From before/)).toBeVisible();
  await take(admin, 'admin-recovery');
  await pages.getByRole('link', { name: 'Invitations' }).click();
  await admin.getByLabel('Note (optional)').fill('Frank, new in the team');
  await press(admin, 'Create');
  await expect(admin.getByRole('img', { name: 'QR code of the link' })).toBeVisible();
  await take(admin, 'admin-invitation');

  await press(computer, 'End call');
  await press(computer, 'Close');
  await computer.getByRole('navigation').getByRole('button', { name: /^History/ }).click();
  await expect(computer.getByText('Bob Lindqvist').first()).toBeVisible();
  await take(computer, 'history');

  // A conversation with a picture, and an answer from the phone.
  await computer.getByRole('navigation').getByRole('button', { name: 'Contacts' }).click();
  await computer.getByRole('button', { name: /^Bob/ }).first().click();
  await computer.getByRole('button', { name: 'Message', exact: true }).click();
  const chat = computer.getByRole('region', { name: 'Bob Lindqvist' });
  await chat.locator('input[type="file"]').setInputFiles({
    name: 'garden.png',
    mimeType: 'image/png',
    buffer: await portrait(computer, '#e8f3d9', '#4d7c0f', '#d4a373', '#5b3a29'),
  });
  await expect(chat.getByLabel('Uploading garden.png')).toHaveCount(0);
  await chat.getByLabel('New message').fill('The picture for Friday');
  await chat.getByLabel('New message').press('Enter');
  await expect(chat.getByRole('img', { name: 'garden.png' })).toBeVisible();
  await phone.getByRole('navigation').getByRole('button', { name: /^Messages/ }).click();
  await phone.getByRole('button', { name: /^Alice/ }).first().click();
  await phone.getByLabel('New message').fill('Lovely. See you there!');
  await phone.getByLabel('New message').press('Enter');
  await expect(chat.getByText('Lovely. See you there!')).toBeVisible();
  await computer.waitForTimeout(500);
  await take(computer, 'messages');
  await pages.getByRole('link', { name: 'Files', exact: true }).click();
  await expect(admin.getByRole('heading', { name: 'Most space' })).toBeVisible();
  await take(admin, 'admin-files');

  // A channel with an app that posts the log of a build, and its code opened large.
  const own = (method: string, path: string, body?: object) =>
    computer.evaluate(
      async ([method, path, body]) => {
        const answer = await fetch(`/api/v1/${path}`, {
          method,
          headers: { 'Content-Type': 'application/json' },
          body: body && JSON.stringify(body),
        });
        return answer.status === 204 ? {} : ((await answer.json()) as Record<string, unknown>);
      },
      [method, path, body] as const,
    );
  const channel = (await own('POST', 'channels', { name: 'releases', topic: 'Builds and releases' })) as { id: string };
  await own('POST', `conversations/${channel.id}/members`, { users: [people[0].id, people[1].id] });
  const app = (await own('POST', `conversations/${channel.id}/webhooks`, { name: 'Builds' })) as {
    webhook: { id: string };
    url: string;
  };
  const picture = (await logo(computer)).toString('base64');
  await computer.evaluate(
    async ([path, picture]) => {
      const bytes = Uint8Array.from(atob(picture), (character) => character.charCodeAt(0));
      await fetch(`/api/v1/${path}`, { method: 'PUT', headers: { 'Content-Type': 'image/png' }, body: bytes });
    },
    [`conversations/${channel.id}/webhooks/${app.webhook.id}/picture`, picture] as const,
  );
  const steps = [
    'dotnet restore src/Meety.Nexus.slnx',
    'dotnet build src/Meety.Nexus.slnx -c Release --no-restore',
    'dotnet test --project src/Meety.Nexus.UnitTests -c Release --no-build',
    'dotnet test --project src/Meety.Nexus.IntegrationTests -c Release --no-build',
    'cd src/Meety.Nexus.Web',
    'npm ci',
    'npm run typecheck',
    'npm run lint',
    'npm test',
    'npm run build',
    'cd ../Meety.Nexus.Admin',
    'npm ci',
    'npm test',
    'npm run build',
    'cd ../..',
    'docker build -t meety-nexus:check .',
  ];
  const build = `Build **#128** of \`main\` passed in 4 min 12 s.\n\`\`\`bash\n${steps.join('\n')}\n\`\`\``;
  await fetch(app.url, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ text: build }) });
  await people[0].post(channel.id, '@alice the notes for 0.7.0 are ready, have a look.');
  await computer.getByRole('navigation').getByRole('button', { name: /^Messages/ }).click();
  await computer.getByRole('button', { name: /releases/ }).first().click();
  const releases = computer.getByRole('region', { name: 'releases' });
  await expect(releases.getByText('the notes for 0.7.0 are ready', { exact: false })).toBeVisible();
  await computer.waitForTimeout(500);
  await take(computer, 'channel');
  await releases.getByRole('button', { name: 'Open the code' }).click();
  await expect(computer.getByRole('dialog')).toBeVisible();
  await computer.waitForTimeout(300);
  await take(computer, 'code-viewer');
  await press(computer, 'Close');
  await releases.getByRole('button', { name: /^Members/ }).click();
  await computer.getByRole('button', { name: 'Edit Builds' }).click();
  await expect(computer.getByRole('button', { name: 'Replace' })).toBeVisible();
  await computer.setViewportSize({ width: 900, height: 900 });
  await take(computer, 'app-editor');
  await computer.setViewportSize({ width: 900, height: 640 });
  await pages.getByRole('link', { name: 'Webhooks' }).click();
  await expect(admin.getByRole('cell', { name: 'Builds', exact: true })).toBeVisible();
  await take(admin, 'admin-webhooks');

  await computer.getByRole('navigation').getByRole('button', { name: 'Devices' }).click();
  const devices = computer.getByRole('region', { name: 'My devices' });
  await devices.getByRole('button', { name: 'Add a device' }).click();
  await expect(devices.getByRole('img', { name: 'QR code of the link' })).toBeVisible();
  await devices.screenshot({ path: `${folder}/add-device.png` });
});
