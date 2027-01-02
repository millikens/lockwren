# Browsers and passkeys

[← Back to the guide](README.md)

Lockwren can fill in your logins right in your web browser. It works with the
free **KeePassXC-Browser** extension in **Chrome**, **Edge**, **Brave**,
**Vivaldi** and **Firefox**.

Lockwren never sends your passwords over the internet. The extension talks
only to Lockwren on your own computer.

## Set it up

You only need to do this once for each browser.

**If you installed Lockwren from the Microsoft Store,** this doesn't work
yet: the Store version can't connect to browsers for now, so it can't use
passkeys either. Until it can, use the installer from
[Lockwren's download page](https://github.com/millikens/lockwren/releases/latest)
instead.

**Step 1: Turn it on in Lockwren.**

1. Open your database.
2. Click **Database › Browser integration…**.
3. Tick **Let browsers fill in logins from Lockwren**.

<p align="center">
  <img src="images/browser-integration.png" width="520" alt="The Browser integration window">
</p>

**Step 2: Add the extension to your browser.**

1. Open your browser's extension store (the Chrome Web Store, Microsoft Edge
   Add-ons, or Firefox Add-ons).
2. Search for **KeePassXC-Browser** and add it.

**Step 3: Connect the browser to your database.**

1. Click the KeePassXC-Browser button in your browser's toolbar.
2. Click **Connect**.
3. Lockwren asks you to name the connection:

<p align="center">
  <img src="images/browser-connect.png" width="420" alt="The Connect a browser? question">
</p>

4. Give it a name you'll know later, such as "Edge on my laptop", and click
   **Connect**.

> **Only connect when you've just clicked Connect in the extension.** If this
> question pops up when you didn't ask for it, click **Cancel**. Another
> program could be trying to get at your passwords.

**For passkeys,** there's one more thing to turn on in the extension. See
[Turn on passkeys in the extension](#turn-on-passkeys-in-the-extension).

**On Linux,** a browser installed from your system's own packages, or from
the browser maker's website, works as on Windows. A browser installed as a
Snap or a Flatpak is kept apart from other programs, so it needs a little
more. See [Snap and Flatpak browsers](#snap-and-flatpak-browsers-on-linux).
Browser integration hasn't been checked by a person on a Mac or on Linux
yet.

### Snap and Flatpak browsers on Linux

**Firefox as a Snap** (the Firefox that comes with Ubuntu) asks your desktop
to start Lockwren's helper for it. Lockwren registers for it when browser
integration is on. The first time, your desktop may ask whether Firefox may
start it: choose **Allow**. If the extension still says it can't connect:

1. In Firefox, go to `about:config` and check that
   `widget.use-xdg-desktop-portal.native-messaging` is **2**.
2. If you once said no, allow it again by running this in a terminal:

   ```
   flatpak permission-set webextensions org.keepassxc.keepassxc_browser snap.firefox yes
   ```

**Chromium as a Snap** can't start programs outside its sandbox at all, so
it can't use Lockwren. Install Chromium or Chrome from its maker's website
or your system's packages instead.

**Flatpak browsers** (Firefox, Chrome, Chromium, Edge, Brave and Vivaldi
from Flathub) can't start programs outside their sandbox unless you let
them. Lockwren puts what each one needs in its folder when browser
integration is on, so the only step left is yours. For Firefox, run:

```
flatpak override --user --talk-name=org.freedesktop.Flatpak org.mozilla.firefox
```

For another browser, use its ID instead of `org.mozilla.firefox`:
`com.google.Chrome`, `org.chromium.Chromium`, `com.microsoft.Edge`,
`com.brave.Browser` or `com.vivaldi.Vivaldi`. Then restart the browser.

> **Think before you do this.** It lets the browser start any program on
> your computer, not just Lockwren's helper, so a flaw in the browser could
> reach further. If that worries you, use a browser that isn't a Flatpak.
> To undo it, run `flatpak override --user --reset org.mozilla.firefox`
> (with your browser's ID). That also undoes any other permission changes
> you made for that browser.

## Fill in a login

Go to a site's sign-in page. The extension asks Lockwren for a login.
The first time a site asks, Lockwren checks with you:

<p align="center">
  <img src="images/browser-access.png" width="480" alt="The Allow access? question">
</p>

- Tick the logins the site may use, then click **Allow**.
- Tick **Remember my answer for** *this site* so Lockwren doesn't ask again.
- Click **Deny** if you didn't expect this site to ask.

After that, click the KeePassXC-Browser icon in the username box to fill in
your login. The extension can also fill in
[one-time codes](one-time-codes.md).

Lockwren must be **unlocked** to fill in logins. If it's locked, Lockwren comes
to the front so you can unlock it.

## See and change your connections

Open **Database › Browser integration…** at any time:

- **Browsers connected to this database** lists each connection by name.
  Click **Disconnect** to remove one. That browser has to connect again
  before it can fill in logins.
- **Remembered answers** lists the sites you said yes or no to. Click
  **Forget all** to make Lockwren ask again for every site.
- Untick **Let browsers fill in logins from Lockwren** to turn it all off.

## Passkeys

A **passkey** is a newer way to sign in, with no password to type or steal.
Many sites now offer one. Lockwren can keep your passkeys in your database,
through the same KeePassXC-Browser extension. Because they're in your
database, they go with it to every computer you use.

### Turn on passkeys in the extension

The extension leaves passkeys to your browser until you turn them on in its
settings. Until then, Lockwren isn't asked, and your browser offers to keep
each passkey itself. Do this once for each browser, after you've
[connected it](#set-it-up), with Lockwren open.

1. Click the KeePassXC-Browser button in your browser's toolbar.
2. Click the gear button (**Settings**). The extension's settings open in a
   new tab.
3. On the **General** page, scroll down to **Passkeys** and turn on
   **Enable passkeys**.
4. Reload any page that was already open. A page only picks up the change
   when it loads.

If there's no **Passkeys** section, the extension hasn't reached Lockwren
yet. Make sure Lockwren is open, click the KeePassXC-Browser button, click
**Reload**, and open the settings again.

Leave **Enable passkeys fallback**, just below, turned on. Then when
Lockwren can't answer, or you click **Cancel** in Lockwren, the browser's
own passkey window opens, so you can still use a passkey kept somewhere
else, such as on a security key.

### Save a passkey

1. On the website, choose to create a passkey (often under your account's
   security settings).
2. Lockwren asks if you want to save it:

<p align="center">
  <img src="images/passkey-save.png" width="480" alt="The Save a passkey? question">
</p>

3. Click **Save passkey**.

Lockwren keeps **Cancel** as the main button here on purpose, so that a
passkey is only saved when you mean to.

### Sign in with a passkey

When a site asks for your passkey, Lockwren shows which one it will use:

<p align="center">
  <img src="images/passkey-sign-in.png" width="440" alt="The Sign in with a passkey? question">
</p>

Pick the account and click **Sign in**.

If the browser shows its own passkey window instead (on Windows, a Windows
Security window), or offers to save the passkey in its own password manager,
Lockwren wasn't asked or couldn't answer. Most often, passkeys aren't
[turned on in the extension](#turn-on-passkeys-in-the-extension) yet, or the
extension has lost its connection to Lockwren, which often happens right
after Lockwren restarts. See
[The browser asks for my passkey instead of Lockwren](troubleshooting.md#the-browser-asks-for-my-passkey-instead-of-lockwren).

## Other questions you may see

Sites can also ask Lockwren to change your database through the extension.
Lockwren always asks you first when a site wants to:

- **update** a saved login with a new password;
- **make a new group** for new logins;
- **delete** an entry.
