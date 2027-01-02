# Logos for websites

Lockwren doesn't include, host or download any logo. It has a list of which
website belongs to which brand. Users who want logos get
[Simple Icons](https://github.com/simple-icons/simple-icons) themselves and
choose that file in Lockwren.

`logos.txt` is the list to edit. This tool turns it into
`Lockwren/Data/brands.json`, which has for each brand:

- `slug`: its ID in Simple Icons, and the name of its file (`icons/paypal.svg`)
- `name` and `hex`: its name and color
- `domains`: its websites
- `sha256`: the fingerprint of the drawing, taken from the text of the path's `d`
  attribute (UTF-8)

Never add the drawings to this repository.

## Reading the user's file

Give a website a logo only if the drawing's fingerprint matches. That way a
tampered file can't put a trusted logo on the wrong website, and other versions
of Simple Icons work for every logo that hasn't changed. Slugs change only in its
major versions.

Users can choose any logo in their file for an entry by hand, also those that
aren't on this list. Lockwren takes their names and colors from the file.

## Changing the list

1. Get Simple Icons, outside this folder. The list was made with 16.41.0
   (commit `985fc895`):
   `git clone --depth 1 --branch 16.41.0 https://github.com/simple-icons/simple-icons`
2. Edit `logos.txt`. To drop a brand, delete its line.
3. Run `dotnet run --project Tools/Lockwren.Logos -- <simple-icons folder>`
4. Commit both files. After moving to another version, update this page too.

`-- --check` changes nothing and needs no copy of Simple Icons. It fails if the
two files don't fit, a domain is listed twice, or anyone could have a site under
a listed domain. CI runs it.

## Licenses and trademarks

Simple Icons is CC0, but some icons have a license of their own. The tool refuses
those, apart from CC0. The logos are still their owners' trademarks.
[GUIDELINES.md](GUIDELINES.md) says what the owners' pages allow, which brands
were left out because of them, and which pages couldn't be read. If an owner
objects, delete the line and run the tool again.

Some well-known brands aren't in Simple Icons. It removed Amazon, Microsoft,
LinkedIn, Adobe, Oracle, Salesforce and others because of their trademark rules.

## Drawing them

Each logo is one path in a 24 x 24 box. Some brand colors are white or nearly so
(Sony, DAZN) and others nearly black, so whatever draws them has to make sure
they can be seen. Do that with the background behind the logo: many owners don't
allow changing its color or shape.

A domain covers everything below it, and the most specific one wins. Compare
whole domain names, never part of the text: `paypal.example.com` isn't PayPal.
