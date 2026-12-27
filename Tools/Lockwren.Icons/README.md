# Plain icons

Lockwren comes with some plain icons, such as a garage or a bank, for entries
without a logo. They're from [Tabler Icons](https://github.com/tabler/tabler-icons)
(MIT license, see `ThirdParty/Tabler/LICENSE`).

The list is in `Lockwren/Services/GenericIcons.cs`: each icon's ID in Tabler
Icons, its name, and the words in an entry's title that get it. This tool puts
the drawings of those icons in `Lockwren/Data/icons.json`.

## Changing the list

1. Get Tabler Icons, outside this folder. The drawings are from 3.62.0 (commit
   `169bd1f`):
   `git clone --depth 1 --branch v3.62.0 https://github.com/tabler/tabler-icons`
2. Edit the list. Keep one icon to a line.
3. Run `dotnet run --project Tools/Lockwren.Icons -- <tabler-icons folder>`
4. Run `dotnet run --project Tools/Lockwren.Strings`, and translate the new
   texts (see `Lockwren/Translations/README.md`).

Tabler Icons also has brand logos, whose names start with `brand-`. The tool
refuses them: they're trademarks, whatever the license says.

## Words

- Whole words only, in the title only. An entry's notes, username and other
  fields are never looked at.
- Leave out words that often mean something else in a title. "Bill" is also a
  name.
- Icons for vague words are marked `By.NothingBetter`, and those that would hide
  the more useful letter `By.Hand`.

## Businesses

Some businesses don't let others show their logos, or aren't in Simple Icons.
`Businesses` in the same file gives their websites an icon for what they do, such
as a shopping cart for Amazon. Never choose one that looks like their logo, and
never use their colors. A business in `Tools/Lockwren.Logos/logos.txt` doesn't
belong here.
