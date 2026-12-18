[![License](https://img.shields.io/github/license/SkyCD/SkyCD.Plugin.Feature.Loans?style=flat-square)](LICENSE)
[![Latest release](https://img.shields.io/github/v/release/SkyCD/SkyCD.Plugin.Feature.Loans?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans/releases)
[![Build status](https://img.shields.io/github/actions/workflow/status/SkyCD/SkyCD.Plugin.Feature.Loans/plugin-tests.yml?branch=main&style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans/actions/workflows/plugin-tests.yml?branch=main)
[![Downloads](https://img.shields.io/github/downloads/SkyCD/SkyCD.Plugin.Feature.Loans/total?style=flat-square)](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans/releases)
[![SkyCD v3.0+](https://img.shields.io/badge/SkyCD-v3.0%2B-blue?style=flat-square)](https://github.com/SkyCD/SkyCD/releases)

# Loans

Loans keeps track of the things you lend out (a camera, a board game, a book), who took them and when they came back. Each item carries its own lending history, and the catalog shows who currently holds an item in a **Lent to** column, marks it with a *Lent* or *Overdue* badge, and lets you search by borrower. The people you lend to live in one shared contact list you can edit, import from and export to vCard (`.vcf`) files.

![SkyCD Options dialog with the Loans contacts page selected](.github/images/SkyCD.Plugin.Feature.Loans-options.png)

## Installation

### From the SkyCD marketplace (recommended)

1. Open SkyCD and go to **Options → Plugins**.
2. Search for "Loans" in the marketplace and choose **Install**.
3. SkyCD activates the plugin; restart is not required.

### Manual installation

1. Download the latest `SkyCD.Plugin.Feature.Loans.<version>.nupkg` from the [releases page](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans/releases).
2. A `.nupkg` file is a ZIP archive: extract it and copy the contents of `lib/` into a new folder under your SkyCD plugin folder (set under **Options → Plugins → Plugin folder**).
3. In **Options → Plugins**, rescan the plugin folder if SkyCD does not pick the plugin up.

## Usage

1. Open **Options → Loans → Contacts** and press **New contact**. Type a name (for example *Alice Johnson*), add a phone number, e-mail or company if you like, then press **Save contact**.
2. Select an item in your catalog, open its context menu and choose **Loans → Mark as lent** (the **Lending** toolbar group has the same *Lend*, *Return* and *Edit loan* buttons). Pick the borrower, keep today's date or type one as `2026-12-16`, and optionally add a due date and a note.
3. Press **Mark as lent**. The item now shows *Alice Johnson* under **Lent to** and a ↗ *Lent* badge; once the due date passes the badge becomes *Overdue*.
4. When the item comes back, choose **Loans → Mark as returned** from the item's context menu and confirm. **Loans → Loan history** opens the item's **Loans** tab, which lists every past loan with its borrower, dates and return date.
5. **Advanced search** now offers *Active loans*, *Overdue loans* and *Borrower*, for example *Borrower* = *Alice Johnson* returns everything she currently holds.
6. To move your contacts between machines or share them, use **Import vCard…** and **Export vCard…** on the contacts page. Importing a catalog that already stores lending data picks up borrowers, loan dates, due dates and return dates on its own and reports anything it could not read.

Lending history is stored on the catalog items, so save in a catalog format that preserves object properties to carry it to another machine. Borrower names and notes are kept in a protected property: use the same catalog password to read them there.

## Configuration

The plugin adds one page, **Options → Loans → Contacts** (screenshot above). The page needs an open catalog; without one it asks you to open one first.

- The list on the left holds every contact, showing its name and display name.
- The **Details** tab edits the selected contact: **Name** is required and must be unique (SkyCD points out an empty or duplicated name under the field), alongside **Display name**, **Company**, **Position**, **Address** and **Comments**. Contact information is edited as rows with an editable type and value; the type list suggests phone, e-mail, web page, fax, messenger and common chat or social platforms, and also accepts a custom name.
- The **Lent items** tab lists what that contact currently holds, with the loan and due dates and an overdue marker.
- **New contact** sits above the list; **Delete contact** and **Save contact** sit below the editor. Deleting asks for confirmation, and a contact that still appears in some history cannot be deleted.
- **Import vCard…** and **Export vCard…** sit below the list and read and write `*.vcf` / `*.vcard` files. Import merges into an existing contact when the e-mail matches, or when a single name matches, and reports how many contacts were added and updated. Export writes standard vCard fields for other apps and keeps repeatable contact methods and custom platform names for reimport into SkyCD.
- Contacts live in the plugin's own SkyCD database, so the same list is available in every catalog.

## License

[BSD-2-Clause](LICENSE). Bundled dependencies retain their own licenses:

- [SkyCD.Text.Encodings](https://github.com/SkyCD/SkyCD.Text.Encodings) (BSD-2-Clause)
- [UTF.Unknown](third-party-licenses/UTF.Unknown) (MPL-1.1)
- [vCardLib](third-party-licenses/vCardLib) (MIT)

## Contributing

- Report bugs and request features through [GitHub Issues](https://github.com/SkyCD/SkyCD.Plugin.Feature.Loans/issues).
- To fix a bug or add a feature, fork the repository and open a pull request against `main`.
- Development setup: the current .NET SDK; check out [SkyCD](https://github.com/SkyCD/SkyCD) at `main` under `.host/SkyCD` (or point the MSBuild property `SkyCDHostRoot` at that checkout); restore requires access to the SkyCD GitHub Packages feed.
- Build and test: `dotnet build SkyCD.slnx -c Release` and `dotnet test SkyCD.slnx -c Release --no-build`.

See [LICENSE](LICENSE) and [third-party-licenses/](third-party-licenses/) for the license and the bundled third-party components.