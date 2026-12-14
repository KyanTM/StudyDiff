# Verification record

Verification ran locally on Windows x64 with .NET 10. The xUnit suite uses real PPTX, DOCX and PDF fixtures, temporary SQLite databases and isolated filesystem directories. The Avalonia inspection runs with Skia rendering and a headless window backend.

| Check | Evidence |
|---|---|
| Comparison and extraction | Tests exercise reordering, moved edits, ambiguous duplicates, repeated headings, meaningful numbers and negation, Unicode, formatting, table cells, slide notes and an image-only PDF page. |
| Source-linked study workflow | The desktop journey creates a course with the course dialog, selects a slide passage, saves a note and flashcard through the editor, updates one review and confirms the other. The fixture loader supplies the document paths directly. |
| Persistence | Integration tests reopen the workspace, restore a new copy from a backup, compare stored originals and verify historical resolutions. |
| Integrity | Tests cover cancellation, malformed input, missing originals, corrupted backups, protected versions, non-reused version numbers, transaction rollback and migration recovery. |
| Study tools | CSV quoting, malformed CSV rollback, practice scheduling and historical multi-source links are exercised independently. |
| Desktop presentation | Inspection opens all eight main navigation screens and renders the real comparison interface in light mode at 1280 × 820 and dark mode at 950 × 630. |
| Browser demo | An offline Chromium run exercises both comparison directions, next/previous navigation, confirmation, identical editions and a 390 px viewport. |

The tests exercise the normal editor and review controls. Native OS file pickers, a clean Windows installation and a screen-reader session require separate manual verification. The local CI-equivalent commands have run. The repository has not been published or run on a hosted GitHub runner.

## Reproduce

Run the build, xUnit and inspection commands in the README. To exercise the static demo, install Python Playwright, then run `python tools/check-portfolio.py --browser <installed Chromium executable>`. To reproduce the large-document scenarios, install python-pptx, python-docx and reportlab, run `python tools/benchmark-fixtures.py`, then `dotnet run --project tools/StudyDiff.Inspection -c Release -- . --benchmark`. Benchmark inputs and test reports belong in the ignored artifacts directory.

## Windows package and contrast checks

The self-contained Windows executable started and opened a StudyDiff window. Windows Installer successfully extracted the MSI to an isolated administrative image. Every file in that image matched the corresponding self-contained publish file by SHA-256. Both release artifacts matched the generated checksum list.

The latest Release solution build completed with zero warnings and errors. All 26 xUnit tests passed. The inspection also exercised both study-item review resolutions. The browser demo ran with networking disabled. Its lowest measured text contrast was 7.41:1 in the tested mobile view. [Desktop measurements by screen](contrast.md)
