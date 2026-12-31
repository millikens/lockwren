# Microsoft Store listing

What's entered in Partner Center for **Lockwren Password Manager**
(Store ID 9NB09HKF92HL), kept here so later submissions and other languages
start from the same text. Partner Center is what counts: if the two differ,
update this file.

## Properties

| Field | Value |
|---|---|
| Category | Security › Personal security; secondary: Productivity |
| Privacy policy URL | https://lockwren.org/privacy.html |
| Website | https://lockwren.org |
| Support contact | https://github.com/millikens/lockwren/issues |
| Uses personal information | Yes: it stores the user's logins (on their computer only), so the privacy policy is given |
| System requirements | Keyboard and mouse recommended |

## Pricing and availability

Free, all markets (and future ones), public and discoverable. No in-app
purchases. Desktop only. It's published as soon as it passes
certification.

## Age rating

IARC questionnaire: "All other app types", every content question No.
Result: 3+ (IARC, PEGI, Microsoft), Everyone (ESRB, USK), All ages
elsewhere.

## Store listing (English)

**Description**

> Lockwren is a free, open-source password manager for your KeePass .kdbx
> files. It uses KeePass's own library, KeePassLib 2.62, for the encryption
> and the file format, keeps everything on your computer, and puts a clean,
> modern app around it.
>
> Open the database you already have: Lockwren reads and saves standard
> .kdbx files, so KeePass and KeePassXC can still open them. There's no
> account to create and no cloud service holding your passwords. Lockwren has
> no telemetry, no ads and no update checks, and doesn't connect to the
> internet on its own.
>
> Lockwren is an independent project. It isn't affiliated with or endorsed
> by KeePass or KeePassXC. It's new, so keep a backup of your database while
> you try it.
>
> Lockwren is free software under the GNU General Public License, version 2
> or later. The source code is at https://github.com/millikens/lockwren.

**What's new in this version**

Left blank until the first version is published, as Partner Center asks.

**Short description**

> A free, open-source password manager for KeePass .kdbx files. Built on
> KeePass's own library, it keeps your passwords on your computer, types
> them in for you, and needs no account.

Until the Store build works with browsers, this says "types them in for
you" (auto-type) where it said "fills them in your browser".

**Product features**

1. Opens and saves standard KeePass .kdbx files
2. AES-256 or ChaCha20 encryption with Argon2, from KeePassLib 2.62
3. Groups, search as you type, and an entry panel you edit in place
4. Lists weak, reused and expiring passwords so you know what to fix
5. One-time codes (TOTP) next to the password they belong to
6. Auto-type: one shortcut types your username and password
7. Copied passwords clear after 12 seconds and stay out of clipboard history
8. Every edit keeps the previous version; moves and deletes can be undone
9. Locks after 5 minutes, and when Windows locks or the PC sleeps
10. Light and dark themes, in 28 languages
11. No account, no telemetry, works offline

Left out until the Store build works with browsers, when they go back in
after 4:

- Fills logins in Chrome, Edge, Firefox, Brave and Vivaldi with the KeePassXC-Browser extension
- Saves passkeys and signs you in with them

**Screenshots** (from lockwren.org, example data only)

1. `main-light-2360.png`: "Your entries in one clear window"
2. `main-dark-2360.png`: "Light and dark themes that follow Windows"

**Search terms** (up to 7)

password manager, KeePass, kdbx, auto-type, KeePassXC, TOTP, password generator

("auto-type" stands in for "passkeys" until the Store build works with
browsers.)

**Developed by**: Lockwren

**Copyright and trademark info**

> © 2026 Lockwren contributors. KeePass is © Dominik Reichl.

**Additional license terms**

> Lockwren is free software, licensed under the GNU General Public License,
> version 2 or later (https://www.gnu.org/licenses/old-licenses/gpl-2.0.html).
> You may copy, change and share it under that licence. The source code is at
> https://github.com/millikens/lockwren.

## Submission options

**Restricted capabilities** (each box takes at most 500 characters)

`runFullTrust` is the only one. 26.3.0's package also asked for
`unvirtualizedResources`; from 26.3.1 it doesn't.

- `runFullTrust`:
  > Lockwren is a desktop password manager for KeePass .kdbx files, built with Avalonia and .NET. It runs as a full-trust desktop app, as its own installer build does. It needs full trust to open and save database files wherever the user keeps them, to auto-type usernames and passwords into the app in front (SendInput), to keep copied passwords out of clipboard history, and to lock when Windows locks or the PC sleeps.

**Notes for certification** (Additional Testing Information page)

> Lockwren is a password manager for KeePass .kdbx files. No account,
> sign-in or internet connection is needed. To try it: on the first screen
> click "Create a database", set a master password, then click "Create
> database". Add an entry with "New entry". This version no longer asks
> for unvirtualizedResources, which 26.3.0 failed on (policy 10.6.3):
> runFullTrust is its only restricted capability, and registry and file
> virtualization are left on. Browser integration isn't in the Store version
> for now, and Database > Browser integration says so. Source code:
> https://github.com/millikens/lockwren
