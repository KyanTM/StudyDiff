# Working with a revised course document

1. **Create workspace** creates a folder inside the parent you select. **Open workspace** expects the directory containing workspace.json.
2. **Create course** records a subject, course code, teacher, description and semester. Select an existing period or enter a new one.
3. **Import files** accepts PPTX, DOCX and PDF. Importing through a document’s **Import version** action explicitly chooses its identity. For general imports, inspect the suggested course document or choose a separate document.
4. Open a library row with Enter, double-click or **Open selected**. The multi-select library can export current originals as a batch. **Version actions** opens, exports, renames or deletes an edition. A version supporting linked sources or resolved evidence is protected.
5. Select a unit and a passage. Create a note, create a flashcard, or attach the passage to an existing item. Notes support headings, bold, lists and Markdown export.
6. Import the revised original. **Compare** displays two version selectors, change filters, a searchable unit list and a reading pane. The pane shares one scroll position across both versions. Unified mode supports paragraph, sentence, word and character comparisons.
7. Open an affected item beneath the comparison or from **Review queue**. Inspect both excerpts. Save an edit, confirm the answer, relink to a specific passage, defer the task or ignore the change. The historical review retains its excerpts, decision and resolution time.
8. **Flashcards → Practice due** reveals each answer before you grade it. Remembered cards use 1, 2, 4, 8 and subsequent doubling intervals capped at 60 days. Again resets the streak and schedules the following day. CSV accepts UTF-8 question, answer and optional tags with quoted commas and newlines.
9. Use **Settings → Create backup** to archive the SQLite snapshot, manifest, originals and folder-monitor settings. **Restore to new folder** verifies checksums and referenced originals. Restored watchers start paused.
10. The optional folder monitor checks a selected directory tree while the application runs. Two matching size/time observations make a file eligible. Automatic import requires the option to be enabled, a previously imported path with a unique document identity and a single strong structural match. Other candidates remain suggestions.

The sample is isolated under the application’s local data directory in `StudyDiff/Samples/Revision studio`. To reset it, switch to another workspace, remove that sample directory and reopen **Open sample workspace**. Personal workspace directories are independent.

Backups include the original source paths stored with editions. Keep backups in a location appropriate for the privacy of your course material.
