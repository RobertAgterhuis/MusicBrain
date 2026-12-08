---
title: Obsidian
summary: Take a map to Obsidian as a vault of linked Markdown notes, edit your notes there, and bring the changes back.
---

## Export {#export}

On a map page, press **Export to Obsidian** in the header, or **Download vault (.zip)** under **Obsidian vault**. Unzip the file and open
the folder in Obsidian as a vault.

**Leave out the export time** makes the file the same every time for the same map, which is handy when you keep vaults in version control.

## What is in the vault {#vault-format}

The vault follows rule `obsidian-export-v2`:

- An index note for the map, linking to every artist.
- One note per artist, named after the artist with the start of its id (`deep-purple--…`), with frontmatter: the artist's id (`mbid`), the
  version and id of your note, and the export time.
- Your note on the artist, between the markers `<!-- sonstellation:note -->`. Only that part comes back on import.
- The facts and the connections, each with its source and licence; connections to other artists of the map as `[[wikilinks]]`, grouped by
  type, so Obsidian's graph view shows the map.
- Your own links, kept apart from the sourced connections.

## Import {#import}

On a map page, under **Bring notes back from Obsidian**:

1. Zip the vault folder.
2. Choose it under **Vault (ZIP)** and press **Import notes**.
3. Read the report: how many notes were updated, the conflicts, how many were unchanged and which files were skipped, with the reason.

Rules (`vault-import-v1`):

- A file is matched to an artist by the `mbid` in its frontmatter, never by its file name.
- Only the text between the note markers is read; everything else in the file is ignored.
- A note is saved only when the note in Sonstellation is still the one you exported. Emptying the text between the markers deletes the note.
- Import is not tied to the map: notes belong to artists, and nothing is added to a map.
- At most 8 MB and 1,000 files per ZIP, 250 notes per import, and a few imports per minute.

## Conflicts {#conflicts}

When a note changed both in Obsidian and in Sonstellation since the export, nothing is overwritten. The report shows both texts — **In the
vault** and **In Sonstellation now** — and you choose **Keep the vault's version** or **Keep Sonstellation's version**. If the note changes
again before you choose, nothing is saved: import the vault again to compare.

A note that was deleted, or deleted and written again, since the export is a conflict too, as is a vault exported before notes carried
their version.

## Troubleshooting {#troubleshooting}

- **That file is not a ZIP**: upload the vault as a ZIP file, not a single note.
- **The note markers are missing or changed**: keep the two marker lines as they are and write between them.
- **No artist id in the frontmatter**: the file was not exported by Sonstellation, or its frontmatter was edited.
- **Imports are busy**: wait a minute and try again.
