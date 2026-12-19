# One-time codes

[← Back to the guide](README.md)

Many websites offer **two-step sign-in** (also called two-factor sign-in or
2FA). After your password, the site asks for a 6-digit code that changes
every 30 seconds. Lockwren can keep these codes for you, so you don't need a
separate app on your phone.

## Set up a one-time code

1. On the website, turn on two-step sign-in. The site shows you a QR code.
2. Look for a link such as **"Can't scan it?"** or **"Enter a key
   manually"**. Click it to see the **setup key**, a long string of letters
   and numbers.
3. In Lockwren, select the entry for that site and click **Edit**.
4. Click **Set up one-time code**.
5. Paste the setup key into the box.

<p align="center">
  <img src="images/otp-setup.png" width="460" alt="The Set up one-time code window">
</p>

Lockwren shows the code it makes from the key. Check that it matches what the
website asks for, then click **Use code**. Finally, click **Save**.

Some sites need special settings. If the site tells you to use them, click
**Options (only if the site says so)**. Most sites don't need this.

> **Tip:** An `otpauth://` link works too. Some sites and other apps give you
> one instead of a setup key.

> **Note:** Lockwren can't read QR code pictures yet. Use the setup key
> instead. Almost every site offers one.

## Use a one-time code

Select the entry. Its code appears in the details, hidden behind dots.

<p align="center">
  <img src="images/entry-details.png" width="380" alt="An entry's details with its one-time code">
</p>

- Click **Copy code** (5), or press **Ctrl+T**, to copy the code. Then paste
  it into the website.
- Click the eye (4) to see the code's digits.
- The number in the corner (3) shows how many seconds are left before the
  code changes. If only a few seconds are left, wait for the next code.

Browsers connected to Lockwren can also fill in the code for you. See
[Browsers and passkeys](browsers-and-passkeys.md).

## Change or remove a one-time code

Click **Edit** on the entry. Next to the code are buttons to change the
setup, or to remove the code.

> **Before you remove a code**, turn off two-step sign-in on the website, or
> set up another way to get codes. If you remove it first, you could be
> locked out of your account.
