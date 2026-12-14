# studyDiff.

**Keep up with what changed.**

When a lecturer replaces a presentation, your summary may still describe the previous edition. StudyDiff keeps both originals, matches slides or sections, and shows which linked notes and flashcards deserve another look. Your study material stays on your computer.

![Actual StudyDiff comparison workspace showing a revised release branch and its linked note](website/portfolio-demo/comparison.png)

## Run on Windows

Install **StudyDiff-1.4.3-x64.msi** for your Windows account, or extract **StudyDiff-1.4.3-win-x64.zip** and run **StudyDiff.exe**. Both distributions include .NET. The MSI is available from the [StudyDiff website](https://studydiff.netlify.app/). Local builds and SHA-256 checksums are written to `artifacts/`. The installer is unsigned.

Choose **Open sample workspace** to explore the fictional Software Architecture course. Open **Compare**, select **Branch strategy**, then open the linked note. **Save update** changes your note and records the resolution. **Still correct** records your decision while preserving your wording.

Choose **Create workspace** for your own material. StudyDiff asks for a parent folder and creates a named subfolder. Add a course and import a document. In a document preview, select a slide or section, select a passage and choose **Create note** or **Create flashcard**. Use **Import version** for a revision you know belongs to that document.

## Supported material

| Format | Comparison unit | Extracted content |
|---|---|---|
| PPTX | Slide in presentation order | Titles, text, table cells, speaker notes, embedded image fingerprints and selected formatting |
| DOCX | Heading-based section | Paragraphs, lists, table cells, embedded image fingerprints and selected formatting |
| PDF | Page | Text lines with approximate vertical position, dimensions, image information and an explicit notice for pages without extractable text |

## Workspace tools

- Import files, drop documents, or import a folder. Matching names prompt a choice. Exact duplicates reuse an original.
- Compare arbitrary editions side by side, in a unified text diff or in a structural view. Filter changes, inspect moved units and navigate with Alt+Up or Alt+Down.
- Write Markdown notes with multiple sources, practice flashcards, and exchange question/answer CSV files. Practice history and source reviews are independent.
- Resolve, defer, ignore or relink a study-item review. Document changes have separate review status.
- Search current or historical passages through the local full-text index. Ctrl+K also opens courses, study items and commands.
- Monitor a selected folder, pause monitoring, change import preferences, back up a consistent workspace and restore into a new directory.

## Development

Install the .NET 10 SDK. Run these commands from the repository root.

```powershell
dotnet restore StudyDiff.slnx
dotnet build StudyDiff.slnx -c Release
dotnet test StudyDiff.slnx -c Release
dotnet run --project src/StudyDiff.Desktop
```

The solution uses Avalonia/XAML, CommunityToolkit.Mvvm, Microsoft dependency injection, EF Core SQLite, FTS5, Open XML SDK and PdfPig. Core records and algorithms have no desktop or database dependencies. Storage handles import transactions, anchor advancement, review history and backup validation. The UI shares a shell view model and composes feature-specific controls.

Run the Avalonia inspection from the root to exercise the editor and review controls and regenerate screenshots and browser sample data.

```powershell
dotnet run --project tools/StudyDiff.Inspection -c Release -- .
```

Open `website/portfolio-demo/index.html` directly for the offline browser demonstration. It uses data exported by the desktop comparison engine. The public portfolio and Windows download are available at [studydiff.netlify.app](https://studydiff.netlify.app/). StudyDiff was developed with Codex assistance.

## Distribution and verification

The Windows CI workflow builds, tests and exercises the desktop controls. The packaging workflow produces a per-user MSI, a self-contained ZIP and checksums when manually triggered or tagged. Download the workflow artifacts and attach them to a GitHub Release when publication is authorized. To package locally, install WiX 4.0.6 with `dotnet tool install --global wix --version 4.0.6` and run `./tools/package.ps1` in PowerShell 7.

See the [verification record](docs/verification.md), [text contrast measurements](docs/contrast.md), [measured benchmarks](docs/benchmarks.md), [architecture](docs/architecture.md), [design decisions](docs/decisions.md) and [user guide](docs/user-guide.md).

## Privacy and limitations

SQLite metadata, originals, backups and generated viewing copies are ordinary local files. Anyone with filesystem access can read them. Workspace privacy depends on your operating-system account, disk encryption and backup location. Logging records the screen and exception type. Opening an original delegates it to the application associated with its format.

Office previews reconstruct extracted content. PDF reading order is approximate for multiple columns, equations and complex layouts. Raster scans require opening the original. The application does not include OCR or a visual PDF comparison renderer. Theme, master-slide and other formatting changes outside the extracted properties can escape detection. Similarity and impact categories are deterministic estimates. Ambiguous source links require a decision.

Windows x64 is the packaged platform. Clean-machine installation, assistive-technology compatibility and other operating systems require additional release testing.

## License

StudyDiff and its original fictional documents are distributed under the [MIT License](LICENSE). Font licenses accompany the assets. The Windows packages include a dependency inventory and the notices distributed with the restored packages.


### First launch and Help (desktop 1.4.3)

The four-step quick tour appears on first interactive launch. Choose **Next**, **Back**, **Finish** or **Skip tour**. Open **Help → Start quick tour** to replay it. Help is available before opening a workspace.

Enter a workspace name in the tour and choose **Create workspace**, or open an existing folder. Create a course in the next step to proceed directly to file import. These actions save real data. Use **Workspaces** in the sidebar to switch between recent folders, create a workspace or restore a backup.

For local files, create or open a workspace, choose **Create course**, enter the subject name and import your first document. Open that document and choose **Import version** when revised slides arrive. For online course links, go directly to **Websites** in your workspace.

### Course websites

Open a workspace and choose **Websites** (choose **Track another link** if you already follow a link). Enter the HTTPS address of the course folder. **Start tracking** saves the first snapshot and follows links to HTML pages inside that folder. Choose **Check now** to compare immediately. StudyDiff also checks hourly while the workspace is open. Expand a check to review added pages, pages no longer reachable and previous/current text. The workspace keeps the ten most recent checks.

For courses that require sign-in, save the rendered page as HTML in your browser and choose **Compare saved HTML copies**. On the next check, select a fresh copy of the same page. This mode compares text and links from that page. Online checks track up to 150 linked pages and read static HTML.

On Windows, enable **Settings → Background monitoring → Start at Windows sign-in** to reopen your last workspace in the system tray at login. Closing the window keeps the hourly checks running. Click the tray icon to review website changes. Right-click it and choose **Quit StudyDiff** to stop until the next launch. StudyDiff requests a Windows notification when a successful comparison finds changes. The PC must be awake and online to check live sites. Saved HTML sources still need a fresh copy.

### Thomas More Canvas PowerPoints (desktop 1.4.3)

In Websites, paste a Thomas More Canvas course file link and choose **Sign in to Canvas**. Sign in through the Microsoft Edge WebView2 window. StudyDiff opens the original Canvas file page and looks for the matching download link. If the dashboard stays open, choose **Open requested file**. If the file page stays open, choose **Download** there. Closing the window cancels setup. Tracking begins after the first successful download. StudyDiff checks the same file ID hourly using the local Canvas browser profile. A successful check downloads up to 100 MB temporarily and records the filename, size and SHA-256 digest. The file contents are not saved to the workspace. A change to the file bytes or filename triggers a notification. A replacement with a different file ID needs a new link. If access expires, choose Sign in to Canvas again. School sign-in policies and file permissions may prevent access.
