# DocumentCompare

DocumentCompare is a Windows desktop application for visually comparing two or three documents side by side.
It is designed for general documents as well as structured legal, policy, and regulation documents.

**Copyright © 2026 blodburn. All rights reserved.**

> This repository is publicly viewable source code, but it is **not open source**. No permission is granted to use, copy, modify, redistribute, sublicense, sell, or create derivative works without prior written permission from the copyright holder. See `LICENSE` for details. Third-party components remain subject to their respective licenses.

## Current release

**V5.21.15 — Code-version comparison hardening**

- Preserve Rust/C# parity for LF and CRLF changes, terminal-newline edits, and last-line insertions/deletions. Report newline-only edits in code review.
- Enable change-number navigation after line 10,000 by rendering actual changed locations in lengthy source files.
- Index Rust folder rename candidates to handle thousands of files efficiently, retaining full byte-for-byte confirmation and conservative duplicate-content handling.
- Validate UTF-8 byte and UTF-16 source offset translations for future Rust native integration, including Korean and emoji.
- Repair the Windows build batch script and architecture documentation links.

**V5.21.14 — Unified code-version comparison, phase 2**

- Add source-code files (Rust, C#, Python, JavaScript/TypeScript, etc.) directly to Version History. They are saved as immutable versions alongside DOCX and TXT files.
- Select a code file's Before and After versions to inspect numbered code lines and clickable change ranges in the familiar Version History panel. The desktop interface currently uses a bounded C# line-diff adapter; code-aware AST analysis is not yet available in the UI.
- Experimental `rust/` now compares whole project directories, identifying additions, deletions, edits, and unambiguous byte-identical moves/renames without following symlinks or traversing build directories.
- Repaired malformed project-source and test-fixture identifiers inherited from the prior source revision so the full comparison regression suite runs again.

## Architecture reviews

- [Rust document-engine migration parity gates and guarded whitespace-port (2026-10-22)](docs/architecture/RUST_DOCUMENT_ENGINE_PARITY_GATE_2026-10-22.md)
- [Phase 2 hardening: code navigation, line parity and directory performance (2026-10-21)](docs/architecture/UNIFIED_VERSION_PHASE2_HARDENING_2026-10-21.md)

- [Phase 2: code-file Version History UI and Rust folder comparison (2026-10-21)](docs/architecture/UNIFIED_VERSION_PHASE2_2026-10-21.md)
- [Phase 1 implementation: immutable version snapshots + experimental Rust core (2026-10-21)](docs/architecture/UNIFIED_VERSION_PHASE1_2026-10-21.md)
- [Unified document/code version management and Rust migration — initial technical review (2026-10-20)](docs/architecture/UNIFIED_VERSION_CODE_RUST_REVIEW_2026-10-20.md)

## Features

- Compare 2 or 3 documents in aligned A / B / C columns
- Manage sequential document versions in the Version History workspace
  - Assign Before / After independently; click an assigned file again to clear that role
  - Before / After markers make the active comparison pair explicit in the version tree
  - Add versions by file picker or by dropping DOCX/TXT/PDF/source-code files onto the Version History panel
  - Save and reopen `.dcv.json` version projects
  - Preserve PDF source snapshots, capture dates, and reviewed text. Reuse previously approved text only when the source snapshot SHA-256 matches; changed files at the same path are separate versions.
  - Reviewed PDF text is saved in the local `.dcv.json` project manifest; the original PDF bytes remain in its `.assets` sidecar. Protect both files as confidential document data.
  - Preview DOCX font/paragraph styles and table rows/cells while reviewing text, structure, and formatting changes
- Highlight deletions with red strikethrough and additions with blue underline
- Preserve decoration across spaces inside one changed phrase
- Article/paragraph-aware alignment for structured documents
- Clickable `[n]` markers that align matching positions across document columns and the Changes pane
- Search across document content and comparison results
- Optional punctuation-aware comparison
- Export comparison results to Excel
- Generate Word Track Changes output for a selected document pair
- Korean / English UI
  - Detects the Windows display language at startup
  - KR / EN can also be switched manually from the menu
- Self-contained Windows x64 distribution
  - Final package contains a single visible `DocumentCompare.exe`
  - The native C# comparison engine is compiled directly into the main executable

## Comparison logic

DocumentCompare follows a **structure-first** comparison model. The engine does not start by running a single flat text diff across the whole file. Instead, it first understands the document structure, aligns corresponding structural units, and only then performs detailed text comparison inside the smallest matched unit.

The intended comparison order is:

1. **Read the entire document**
   - The whole visible document is part of the comparison: title, dates, preamble/introduction, chapter/section headings, articles, numbered items, ordinary paragraphs, lists, and tables.
   - In legal/article mode, an article is an alignment boundary; it is **not** a filter that excludes non-article content.

2. **Detect document type and structure**
   - General documents are interpreted roughly as: `document → heading → subheading → paragraph → list → sentence → word/punctuation`.
   - Legal/policy/regulation documents are interpreted roughly as: `document → chapter → section → article → paragraph/item → sub-item → sentence → word/punctuation`.
   - Tables are treated as structural content rather than flattened into surrounding prose.

3. **Align large structural units first**
   - Match equivalent units such as `chapter ↔ chapter`, `article ↔ article`, `heading ↔ heading`, and `paragraph ↔ paragraph`.
   - Alignment considers number/label, title, text similarity, surrounding order, and internal structure instead of relying only on physical position.
   - Renumbered or moved articles can still be treated as the same logical unit when title/content lineage supports it.

4. **Align lower-level structure inside matched units**
   - After an article is matched, its internal structure is aligned again at progressively smaller levels such as paragraph/item → sub-item → lower numbered item.
   - Added units remain additions; missing units remain deletions instead of being force-matched to unrelated content.

5. **Run text diff only after structural alignment**
   - Detailed comparison is performed inside the smallest matched structural unit.
   - The comparison then descends through sentence/phrase/word/punctuation level as appropriate.
   - This avoids treating the entire document as one undifferentiated LCS/diff stream.

6. **Classify the change**
   - Changes are classified as modification, insertion, deletion, movement, renumbering, or structural change where applicable.
   - A deletion + insertion that is clearly one logical rewrite can be presented as a single `old → new` modification, while unrelated structural items remain separate.

7. **Build the on-screen review model**
   - A/B/C columns show aligned content with shared `[n]` change markers.
   - Deleted text is shown with red strikethrough and inserted text with blue underline.
   - Review presentation is optimized for human inspection and may group changes differently from exported files.

8. **Generate exports from the same comparison judgement, with output-specific presentation**
   - **Excel** presents the comparison as a review table, splitting structured legal content into article/item-level rows and arranging comparison columns for spreadsheet review.
   - **Word Track Changes** uses the selected revised/final document as the physical baseline and reconstructs the previous state as tracked revisions, so accepting all revisions should reproduce the revised document.
   - Screen, Excel, and Word output therefore share the same comparison judgement, but do not have to use identical visual grouping.

For three-document comparison, DocumentCompare evaluates the relevant document pairs (normally `A↔B`, `B↔C`, and optionally `A↔C`) while using the selected base document as the alignment axis for the review view.

> Core principle: **read the whole document → detect structure → align large units → align lower-level units → run detailed text diff → classify changes → render/export the result.**

## Supported input

- `.docx`
- `.txt`
- `.pdf` (text extraction; local Korean/English OCR for scanned pages)

PDF support uses PDFium and TesseractOCR. OCR runs locally without uploading documents.
Prepare the pinned Tesseract language data before building with `pwsh ./scripts/Prepare-OcrModels.ps1`.
The application embeds the verified models when present; builds without them reject scanned pages with a clear error.
The OCR build supports up to 500 pages per PDF, subject to the existing 40 MiB document size limit and extraction limits.
Set `DOCUMENTCOMPARE_PDF_FORCE_OCR=1` before launching to force optical recognition for pages with paint objects.
The first PDF input version compares extracted text rather than PDF graphics or exact table geometry.
Low-confidence or empty OCR results stop comparison rather than silently marking text as deleted.
PDFium and TesseractOCR native runtime dependencies must be available; portable single-file distribution requires independent verification.
The embedded models are from tessdata_fast 4.1.0, Apache-2.0 licensed; the license is included as a resource.

## Build

### Requirements

For building from source:

- Windows 10/11 x64
- .NET 8 SDK

### Build the release

Run:

```bat
BUILD_AVALONIA_RELEASE.cmd
```

The distributable executable is created at:

```text
DEPLOY_PACKAGE\DocumentCompare\DocumentCompare.exe
```

A portable ZIP is also generated under `DEPLOY_PACKAGE`.

To check only the Avalonia project build, run:

```bat
CHECK_AVALONIA_BUILD.cmd
```

## Source layout

The repository separates its C# application and Rust native engine:

~~~text
DocumentCompare/
├── csharp/
│   └── DocumentCompare.Avalonia/
│       ├── Engine/                C# document I/O, export, fallback and adapters
│       ├── Controls/              Desktop comparison views
│       ├── Models/                Comparison and review models
│       ├── Views/                 Avalonia windows and dialogs
│       ├── Localization/          Language resources
│       └── DocumentCompare.Avalonia.csproj
├── rust/
│   ├── src/                       Native comparison algorithms and FFI
│   ├── Cargo.toml
│   └── Cargo.lock
├── tests/                         C# regressions, Golden fixtures and parity tests
├── docs/                          Architecture and migration documentation
├── .github/workflows/             Windows and Rust CI
├── BUILD_AVALONIA_RELEASE.cmd     Portable Windows single-EXE build
└── CHECK_AVALONIA_BUILD.cmd       C# build verification
~~~

**Runtime:** The Avalonia UI, Word/DOCX reading and Word/Excel export
remain in C#. Legal article lineage, item matching, table-row/cell correspondence,
general block matching, token-anchor selection and supported sentence-review
operations run in Rust first, with C# fallbacks where necessary. This directory
separation does not imply that the C# comparison engine has been entirely
ported to Rust.

To validate either side independently:

~~~text
cargo test --manifest-path rust/Cargo.toml
dotnet build csharp/DocumentCompare.Avalonia/DocumentCompare.Avalonia.csproj
dotnet run --project tests/DocumentCompare.Regression/DocumentCompare.Regression.csproj -c Release
~~~

## License / Copyright

Copyright © 2026 blodburn. All rights reserved.

This software and its source code are proprietary. Public availability of this repository does not grant an open-source license or any right to reuse, modify, redistribute, sublicense, sell, or create derivative works. See `LICENSE` for the complete notice.

## Regression tests

Run the native comparison/export regression suite after engine or OpenXML changes:

```text
dotnet run --project tests/DocumentCompare.Regression/DocumentCompare.Regression.csproj -c Release
```

On Windows, `RUN_REGRESSION_TESTS.cmd` runs the same suite. It covers legal article lineage and item notation, DOCX visible-text consistency, table row track changes, textbox extraction, existing-revision safeguards, BOM-less UTF-16 input, Roman article headings, and OpenXML validation.
