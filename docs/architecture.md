# Architecture
The desktop client calls the workspace service on a background task. The service reads bounded snapshots through the parser, stores content-addressed originals and commits versions, comparisons and review evidence together in SQLite. The comparison engine accepts immutable records and has no filesystem or UI dependency.
Original and resolved source locations are distinct. A review records both excerpts at the time of detection. Updating a document never edits a personal answer.
The structured preview displays extracted paragraphs and table content. Open the stored original for the author's page layout.

## Import transaction

```mermaid
flowchart LR
    File[Selected file] --> Copy[Bounded staging copy]
    Copy --> Hash[SHA-256]
    Hash --> Extract[Cached units or parser]
    Extract --> Choice[Confirm document identity]
    Choice --> Version[Allocate version number]
    Version --> Match[Compare units and advance anchors]
    Match --> Commit[Commit metadata, FTS and review evidence]
```

Staging files are deleted on cancellation and parsing errors. A transaction allocates the edition number and writes its normalized units, comparison and reviews. The original is moved into content-addressed storage before the database commit. A crash at this boundary can leave an unreferenced blob. Backups enumerate referenced digests from a consistent SQLite snapshot.

## Unit matching

Original display text stays with its block. Normalization uses Unicode canonical composition, whitespace folding, soft-hyphen handling and common bullet cleanup. A structural key includes title, block types, normalized text and image digests. Unique equal keys match first. An inverted token index narrows candidates for the remaining units. Title agreement and token-set overlap weight candidate edges. Each unit can be assigned once. Competing edges with near-equal scores produce an ambiguous result.

The longest increasing subsequence of target positions separates reordering from a position shift caused by insertion. Moved units can also contain edits. The fine diff uses tokenized LCS with a bounded matrix and falls back to whole-passage display when the bound is exceeded.

## Sources and review evidence

An anchor retains its original edition, unit and passage plus the latest resolved edition, position and quote. A move with identical text advances the location. A missing unit can resolve through a unique identical passage elsewhere. A changed or uncertain source creates a review with previous and proposed text. Historical anchors replay intervening editions. Note revision, learning progress and review resolution use separate fields.

## Resource boundaries

Document archives have entry, expanded-size and XML limits. OPC entries are accessed through the SDK. No extraction to arbitrary archive-supplied paths is required. Restore accepts only recognized configuration files, a database snapshot and hash-named originals, checks the manifest, verifies cross-references and promotes a staging directory only after validation. The parser runs in-process, and a pathological PDF can still consume resources. Text extraction does not execute embedded scripts.
