# Design and architecture decisions

## Local workspace and SQLite

A workspace is a movable directory with a small JSON identity file, one SQLite database and immutable originals. Local transactions keep references, comparisons and review evidence consistent. Full-text search uses an FTS5 table updated inside the import transaction. The schema revision is recorded in the identity file. Migration steps can resume after an interrupted metadata write.

## Desktop and dependencies

Avalonia supplies native desktop windows, keyboard focus, a styling system and a headless test backend. CommunityToolkit.Mvvm supplies shell state notifications. The app composes dependencies at startup. The independent Core library keeps structural matching available to tests and inspection tools.

The Open XML SDK opens OPC packages and resolves internal part relationships. The parser reads bounded XML and maps drawing paragraphs and Word structures into a shared model. PdfPig reads embedded PDF text and images locally. Neither path invokes Office, executes macros or downloads external document relationships. Selection used stable NuGet packages with public source and redistributable licenses. PdfPig uses Apache-2.0. Avalonia and the Open XML SDK use MIT. See [PdfPig](https://github.com/UglyToad/PdfPig), [Avalonia](https://github.com/AvaloniaUI/Avalonia) and [Open XML SDK](https://github.com/dotnet/Open-XML-SDK).

## Originals and extraction

The file digest identifies stored bytes across courses. Course-scoped edition records preserve logical ownership, filename, import time and parsed units. Repeated imports reuse parsed content with the same digest, format and parser revision. File suffixes are checked against supported formats. Opening an original creates a viewing copy under the workspace previews directory.

## Deterministic matching and anchors

Unique exact matches retain identity across reorders. Similarity and sequence analysis handle candidate pairs and changes in relative order. Equal competing candidates carry ambiguity through to the review queue. A student can inspect the evidence and choose a new passage. Notes and answers are edited only through explicit user actions.

## Preview strategy

The desktop and browser demo display structured text, changed paragraphs, word-level differences and extracted document order. Opening an original provides its native layout. Raster images contribute fingerprints. They are not reinterpreted as text.

## Brand and design iterations

The document outline and revision mark appear on yellow navigation, the icon and the wordmark. Paper reading areas use thin neutral borders. Purple indicates revision selection. Insertions and deletions use both color and visible signs. IBM Plex Sans carries controls and reading text, Space Grotesk carries headings and IBM Plex Mono carries metadata.

The first rendered comparison exposed very thin body text from the variable font. The second iteration switched to IBM’s static desktop weights, added signed change lines and replaced the default selection blue with revision purple. A reduced-width dark render exposed fixed light-mode red and green values. The final style resolves those colors from the active theme. The navigation uses consistent original outline symbols with visible text labels.

Light tokens are yellow #F6E547, ink #191919, paper #F7F7F5 and revision purple #7145C6. Dark surfaces use #171717 and #222221 with #AB8BFA for revision selection. Editable logo variants are in `brand/`.
