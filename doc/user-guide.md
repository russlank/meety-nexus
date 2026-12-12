# User guide

Meety Nexus lets you call people who have an account on the same server. You
need a browser and a code from the person who runs the server.

- [Sign in](#sign-in)
- [Call somebody](#call-somebody)
- [When somebody calls you](#when-somebody-calls-you)
- [Your calls](#your-calls)
- [Your devices](#your-devices)
- [Install Nexus](#install-nexus)
- [When something does not work](#when-something-does-not-work)
- [Light or dark](#light-or-dark)
- [What others can see](#what-others-can-see)

## Sign in

1. Open the link that you got, or the address of Nexus.
2. Type the code, if it is not there already. Small letters are fine, and you
   may leave out the hyphens.
3. Give this device a name that you will recognize later, and press **Sign in**.

<img src="images/sign-in.png" width="640" alt="Signing in with a code and a name for the device">

There is no password. The code works once. From then on this browser stays
signed in until you sign out.

Do this on every device with which you want to be called. How to add more
devices yourself: [Your devices](#your-devices).

## Call somebody

<img src="images/start.png" width="640" alt="Contacts: the saved people, and the details of one of them">

The pages are on the left, on a phone at the bottom: **Contacts**, **History**,
**Devices** and **Settings**.

1. On **Contacts**, type at least two letters of a name under **Find people**, or
   use your saved contacts. **Ctrl K** jumps to the field.
2. Press the telephone for an audio call, or the camera for a video call.

Press a name to see the details: your last calls with this person, and the star.
Press the star to save somebody in your contacts. Only you can see them.

While you wait, the page says what happens:

<img src="images/calling.png" width="640" alt="A call that rings at the other side">

| You see | What it means |
|---|---|
| Connecting… | Nexus is looking for a device of the other person |
| Ringing… | It rings there. You hear the waiting tone |
| … is in a call | Try again later |
| … cannot be reached | None of their devices is connected. They will see a missed call |
| No answer | It rang for 45 seconds |
| Declined | The other person does not want to talk now |

When the other person accepts, the meeting opens in a new tab. The first time,
the browser asks whether the page may use the microphone and the camera, and
Meety asks for your name. In an audio call the camera stays off; you can turn
it on in the meeting.

If no tab opens, press **Open meeting**:

<img src="images/ready.png" width="640" alt="The meeting is ready">

**When you have finished,** leave the meeting, and press **Hang up** in Nexus.
Until then you are "in a call", and others cannot call you. If you forget it,
Nexus ends the call soon after both of you have left the meeting, usually within
two minutes.

## When somebody calls you

<img src="images/incoming-phone.png" width="260" alt="An incoming call on a phone">

It rings on all your devices. **Accept** on one of them; the others stop. On
another page than **Contacts** the call appears in the corner.

| Button | What it does |
|---|---|
| Accept | Opens the meeting on this device |
| Decline | The caller sees "Declined". All your devices stop ringing |
| Mute | This browser is silent for this call. Others go on ringing, and you can still accept |

### So that you hear it

Nexus rings only while its page is open in a browser. A tab in the background
is enough.

- **Click once on the page** after opening it. Browsers do not allow sound
  before. If a button **Turn on sound** is there, press it.
- Under **Settings**, press **Turn on notifications** to see calls while you use
  another program.
- Under **Settings**, **Ringing**, you choose the tone, or switch the sound off
  for all your devices.
- A phone stops pages in the background soon after you turn off the screen. Nexus
  then cannot ring there.

## Your calls

**History** shows the last 30 days. Missed calls that you have not seen are
marked **New**; their number is on **History** and in the title of the page.
They count as seen when you open **History**. Press the telephone or the camera
in a row to call that person again.

**Clear history** removes your calls on all your devices. The other people keep
theirs.

## Your devices

**Devices** shows where you are signed in.

**Add a device:** press **Add a device**, then scan the picture with the
other device, or type the code there. It works once, for 10 minutes.

<img src="images/add-device.png" width="560" alt="A code for another device, also as a QR code">

**Remove a device** that you lost or gave away. It is signed out at once.

**Sign out** on a computer that others use. If it is your only device, you need
a new code from the person who runs the server to come back.

**Do you see a device that you do not know?** Remove it, and tell the person who
runs the server.

## Install Nexus

Chrome and Edge can install Nexus as an application: press the install symbol
at the right of the address, or **Install Meety Nexus** in the browser's menu.
Nexus then has its own window and an icon like other programs. It still rings
only while its window is open.

Browsers may also allow sound in an installed application without a click
first. If **Turn on sound** stays, click once in the window.

## When something does not work

| Problem | Try this |
|---|---|
| "This code is not valid" | It was used already, or is too old. Ask for a new one |
| "Not connected. You cannot be called." | Check the network. Nexus connects again by itself |
| It does not ring | Click on the page once, and look at **Settings**, **Ringing**. Is the computer's sound on? |
| No notifications | The browser blocks them. Press the symbol beside the address to allow them |
| The meeting does not open | The browser blocks new tabs. Press **Open meeting**, and allow them for this page |
| No sound or picture in the meeting | That part is Meety. See its [user guide](https://github.com/russlank/meety/blob/main/doc/user-guide.md) |
| "No free meeting" | All meetings of the server are in use. Try again later |
| You cannot call anybody, because you are "in a call" | Press **Hang up** in the old call |

## Light or dark

Nexus follows the setting of your system. The sun or moon at the top switches
between light and dark; **Settings**, **Appearance** goes back to the system.
This counts only for this browser.

## What others can see

- Everybody with an account can find your name and call you. They cannot see
  whether you are connected before they call, or who is in your list.
- The people who run the server see your name, your devices, how many calls
  there were and who is in a call now. They cannot listen: Nexus does not carry sound
  or pictures.
- What you say and show goes through Meety, not through Nexus. Nexus only asks
  Meety whether the meeting is still running, not who is in it.

More: [Security and privacy](security.md#privacy).
