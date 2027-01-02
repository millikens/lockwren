# Accessibility and translated layouts: what's been checked

This page records what has been checked about using Lockwren with the
keyboard, with a screen reader, at different sizes and in each of its 28
languages, and what hasn't. Last updated 19 December 2026.

## The automatic check

`Lockwren.Tests --check-layout` opens every window, dialog and menu that the
user guide's pictures show, in every language, with the made-up sample
database. `--check-layout=de,fi` checks just those languages. It looks at:

- **Text that's cut off:** a line of text that needs more room than it has,
  or that runs past the edge of what it's in. Text that ends in "…" on
  purpose (names, web addresses and paths, which can be any length) isn't
  counted.
- **Controls off the window:** a button or box that starts or ends past the
  window's edge.
- **Small screens:** a dialog bigger than 1093 × 576, the room on a
  1366 × 768 laptop screen at 125% scaling, less the taskbar. The main window
  is also checked at its smallest, 960 × 600 (the size of a window snapped to
  half of a 1920 × 1080 screen, roughly).
- **Keyboard:** Tab, starting from the window's first control, reaches every
  button, box, list and slider that's showing. A list's items are reached
  with the arrow keys once Tab is in the list, and menus with the arrow keys.
- **Screen-reader names:** every control a person uses has a name a screen
  reader can say, and it isn't a program's internal type name.
- **Hidden controls:** controls faded out until they're needed (such as Save
  while you're only viewing an entry) aren't offered to screen readers.

The windows checked: unlock, create a database, the main window (and on a
small screen), entry details, history, the entry editor (and its extra
fields), the password generator, weak passwords, the Database and group
menus, one-time code setup, the auto-type question, Settings, browser
integration, connecting a browser, a browser asking for a login, saving and
choosing a passkey, changing the master key, the lock screen, and a save
conflict.

GitHub Actions runs the check on Windows, on a Mac, and on Linux (on a
1920 × 1080 virtual screen, with Japanese and Chinese fonts installed) for
every change to main and every pull request, in a job of its own next to the tests. A
problem fails the build, and a release can't be made from it.

## Results, 19 December 2026

| Where | Languages | Result |
|---|---|---|
| Windows 11 (x64), the maintainer's PC | All 28 | No problems |
| Windows Server 2025 (x64), GitHub Actions, 1024 × 768 screen | All 28 | No problems |
| Ubuntu 26.04 (x64), GitHub Actions, 1920 × 1080 virtual screen | All 28 | No problems |

What the first run found, and what was done:

- **Screen readers had no name** for the master password boxes, the
  show-password button on the unlock screen, the search box, the group and
  entry lists, the sort menu, the password length slider, the language,
  auto-lock and auto-type shortcut settings, the browser connection name box,
  and the auto-type and passkey lists. Each now has one, taken from the words
  shown beside or above it where there are any.
- **The group and entry lists read out an internal name**
  ("Lockwren.ViewModels.NavItem") for every row. They now say the group's or
  entry's name.
- **Typing in a list did nothing** (found by trying it by hand), though in
  Windows' own lists it goes to the row that starts with what's typed. The
  group and entry lists, and the lists to choose an entry or a passkey from,
  now do this: type a name, or type its first letter again to go on to the
  next row that starts with it. The row found is chosen and has the focus,
  so a screen reader says it and the arrow keys carry on from it.
- **Buttons faded out** between viewing and editing an entry (Edit, Save,
  Cancel, History, Delete, the copy buttons and others) were still offered to
  screen readers. They're now hidden from them until they show.
- **Notices and errors** (such as "Password copied", a wrong master password,
  or a problem in a dialog) should be said by screen readers when they
  appear. A first try with Narrator found they weren't: Avalonia tells
  Windows about changed text only if a screen reader has already looked at
  it, and an error line that was empty until then never has been. On Windows
  they're now sent as announcements (UI Automation notifications) from the
  text itself, which screen readers say at once; this needed a small
  addition to Avalonia (see `ThirdParty/README.md`). A UI Automation
  listener, which hears what a screen reader hears, got each error once, and
  the clipboard's notice once for each copy rather than at every second of
  its countdown. On the Mac and Linux they're only marked as live text, which
  hasn't been tried.
- **On a small screen**, the search box's hint in Greek and the Website
  column heading in Klingon didn't fit. They now end in "…", and screen
  readers still get all of the search box's hint.
- **On Linux**, whose fonts are wider than Windows', headings were cut off
  in French, Swahili, Portuguese, Slovak, Greek, Bulgarian and Russian: on
  the Create a database screen, in the auto-type and passkey questions, the
  version line, the password generator's strength and the one-time code
  options. Every dialog heading now goes onto a second line when it needs
  to.
- **The list's title** (a group's name, or a heading such as "All entries")
  was cut off at the window's smallest size in Greek, and a long group name
  would be anywhere. It now ends in "…", as does a long file name in the
  recent files list.

## On a Mac, 20 December 2026

The check now runs on a Mac too (Apple silicon, the system's own fonts), in
all 28 languages. It found one problem: in Japanese and Chinese, **Change
master key** was 590–594 pixels tall, more than a small laptop screen has
room for (576). Its options now scroll, with the error and the buttons
staying in sight below them, as in Settings.

The first window of a run on GitHub's Macs never gets a size, so nothing in
it can be measured against what it's in. Text there is still checked
against its own width, and the same panel is checked properly in the next
window (creating a database).

## Larger text, 20 December 2026

Avalonia follows the system's display scaling, which makes everything
bigger, but not Windows' **Accessibility › Text size** or GNOME's **Large
Text**, which make only the text bigger. So Lockwren does it itself: every
size of text is a resource (`KpSize14` and so on, and Fluent's own
`ControlContentThemeFontSize`), set to its usual size times the text size
(`Services/TextSize.cs`). **Settings › Text size** follows the system, or
sets 100% to 200% for Lockwren alone. The letter in each entry's coloured
circle stays its usual size, to fit the circle.

The layout check also runs at 225%, the most Windows' Text size goes to
(`--text-size=225`), in every language. At first it found 16 problems in
English and some 60 more across the other languages, all of them text with
no room to grow:

- four dialogs got taller than a small screen. Every dialog laid out as one
  panel now scrolls above its buttons, which stay in sight
  (`Dialogs.FitScreen`);
- buttons' words, sidebar headings, two hints and a few notes were cut off.
  They now go onto a second line;
- the search box couldn't get narrow enough on a small screen; it can now,
  with its hint ending in "…".

## Contrast themes, 20 December 2026

With a Windows contrast theme on, Lockwren now takes its colours from the
theme: text, backgrounds, borders, links, the selected row, buttons and
disabled text, in every window, and again whenever the theme changes.
Before, it kept its own light or dark colours, because Avalonia draws
everything itself and Windows can't recolour it.

Every window in the guide's pictures was drawn in two made-up contrast
themes, one dark and one light (`--contrast=dark` and `--contrast=light`),
and looked at. That found, and fixed:

- **The selected row** kept Lockwren's own colour, and its text the
  theme's text colour, which can be hard to read on the theme's highlight.
  Now it's the theme's highlight, with everything in it in the highlight's
  text colour, "Expires in 9 days" too.
- **Warnings in dialogs** (orange and red) were fixed colours. They now use
  Lockwren's warning colours, which follow the theme.
- **The unlock screen's blue panel** stays blue in a contrast theme no more:
  it takes the theme's background and text colours.
- **Icons** on a switched-on toggle, and on a highlighted button that's
  turned off, couldn't be seen. They now follow the theme too.

Still Lockwren's own: the coloured circles with each entry's first letter
(white on a colour chosen to be readable). The password strength bar uses
the theme's text colour. Lockwren hasn't been tried with a real contrast theme by a person
yet.

## Checked before

While Lockwren was being translated (commit `b151ed7`), the windows were
looked at in German, one of the longest languages, from screenshots taken
with `--screenshots=<folder> --lang=de`. That's when the toolbar learned to
show only its icons when its labels don't fit, the sidebar's names to wrap,
and the date column to be wider. The screenshot tool still prints any text
that's cut off.

The existing tests also check that screen readers and input methods are
never told a hidden password (`Accessibility` and `InputMethods` in
`Lockwren.Tests`).

## Not checked yet

- **A real screen reader, properly.** Narrator on Windows 11 has been tried
  only briefly: it said a wrong master password once that was fixed (see
  above). Nobody has used Lockwren for real with Narrator, NVDA or JAWS on
  Windows, VoiceOver on a Mac, or Orca on Linux. The check reads the names
  Avalonia gives screen readers, but not what a screen reader actually says.
- **GNOME's Large Text by a person.** Lockwren reads it through the
  desktop portal, as Avalonia reads the light or dark setting, but nobody
  has turned it on and looked.
- **The focus outline.** It comes from Avalonia's standard theme, which
  draws one around whatever has keyboard focus; text boxes and drop-down
  menus show focus with their border instead. Lockwren doesn't turn either
  off, but nobody has looked at it window by window.
- **Right-to-left languages.** None are offered yet, so right-to-left
  layout hasn't been checked.

## Running it

```
dotnet run --project Lockwren.Tests -c Release -- --check-layout
dotnet run --project Lockwren.Tests -c Release -- --check-layout=de,fi
dotnet run --project Lockwren.Tests -c Release -- --check-layout=en --contrast=dark
```

On Linux without a desktop, put `xvfb-run --auto-servernum` in front. Each
language takes about 20 seconds on a fast PC. A problem is printed with the
window it's in, such as:

```
FAIL  el: 1 problem(s)
        main-window-small: cut off: "Αναζήτηση σε όλες τις καταχωρήσεις (Ctrl+F)" needs 286, has 253
```
