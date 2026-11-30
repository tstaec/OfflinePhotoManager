# Photo Manager

A Linux-compatible photo manager with an ASP.NET Core API and Angular frontend.

## Requirements

- .NET 10 SDK
- Node.js 24 and npm

## Run locally

Start the API in one terminal. It listens on loopback:

```sh
dotnet run --project src/PhotoManager.Api --urls http://127.0.0.1:5000
```

In another terminal, install frontend dependencies and start Angular:

```sh
cd src/PhotoManager.Web
npm install
npm start
```

Open the local URL printed by Angular. Its development proxy forwards `/api`
requests to the local .NET service. Use the **Choose library** menu to browse
folders and select a library. The picker lists directories only, skips symbolic
links, and excludes `/proc`, `/sys`, and `/dev`. The selected path is stored in
`selected-library.txt` under the app data directory. Selecting a folder does not
scan it; a separate confirmation is required to start a read-only scan. Normal
scans skip files whose size and modification time match a complete catalog
entry. Enable full verification in the confirmation dialog to re-read and
rebuild every supported file; use this when content may have changed without
changing either metadata value. The Angular app can be built with `npm run build`.

## Data and original files

- Original photos and videos remain in the configured folder. Indexing opens
  source files for reading; it does not move, rename, rewrite, or delete them.
- By default, the SQLite catalog and generated JPEG previews are stored under
  `$XDG_DATA_HOME/photo-manager` or `~/.local/share/photo-manager`. The data
  directory is restricted to the current Linux user. The selected library path
  is stored separately in `selected-library.txt`. The database stores relative
  media paths, file size and modification time, EXIF capture date when
  available, image dimensions, image SHA-256, optional visual signatures,
  duplicate-analysis jobs and review decisions, photo-quality check jobs and
  findings, optional face locations and embeddings, person names and photo
  assignments, and processing errors. Previews are stored separately under
  `thumbnails/`; optional face-analysis models are stored under `people-models/`.
- The app displays the exact selected folder and data location in a
  confirmation dialog before starting a scan. Do not start a scan against a
  personal library until you have reviewed that path and behavior.
- Supported image extensions include JPEG, PNG, GIF, WebP, BMP, TIFF, HEIC/HEIF,
  and common camera RAW formats.
  Decoding support depends on the system formats available to Magick.NET; files
  that cannot be decoded are retained in the catalog with a visible error.
  Videos are discovered and cataloged by name, size, and file date, but do not
  yet have previews or duration metadata.
- The workspace `TestData/` directory is local-only test input and excluded
  from version control. Automated tests use generated files in temporary
  directories. Never modify, move, or upload `TestData/` originals.

## Optional people detection

People detection is disabled until you explicitly opt in from the app. It
processes indexed images locally, and downloads two SHA-256-verified OpenCV Zoo
models (about 37 MB) into the app data directory when first started. Photos and
face data are not uploaded. Face locations and biometric embeddings are kept in
the local catalog; names are only added by you, and similar-face suggestions
never assign a name automatically. You can remove face data, names, and photo
assignments from the catalog at any time.

Writing person information to image metadata is a separate, per-photo action.
It writes assigned names to an `.xmp` sidecar, preserving unrelated XMP data;
the original image is never rewritten. Removing local people data does not
remove or change existing XMP sidecars. Face analysis currently uses the
OpenCvSharp Ubuntu 24.04 x64 native runtime package. Other Linux distributions
and architectures have not been verified and may need a compatible OpenCV
runtime package. On Ubuntu 24.04 x64, install the native Tesseract dependency
with `sudo apt install libtesseract5` before running face analysis.

## Current scope

The current milestone provides read-only media indexing, metadata storage,
separate thumbnails, cancellable background scan jobs with incremental rescans,
paginated browsing, and optional locally processed people detection with
user-assigned names, person filtering, and explicit XMP-sidecar export.
The photo list supports an exact calendar date or an inclusive date range, using
the capture date when available and the file date otherwise.
Clicking a preview opens an enlarged view, and its path links to the original
image served read-only through the local API. Duplicate analysis is an explicit,
cancellable local job, separate from ordinary indexing. It compares existing
SHA-256 hashes for exact copies and computes rotation-aware perceptual signatures
for visual candidates; the current visual threshold is a minimum Hamming
distance of 4 out of 63 bits. Results retain one qualifying visual match per
distinct file content to avoid producing every pair in a dense visual cluster;
exact matches include each file in the group. Suggestions are paginated and can
be marked duplicate or not duplicate. Duplicate and quality review sections
collapse as a whole; their individual photo entries stay visible when expanded.
Files named `YYYYMMDD_number` with the
same eight-digit date and different numeric suffixes are excluded from duplicate
suggestions, including exact matches. A file can be marked for deletion from
browsing or review; this only hides it from the library and future analyses.
Marked files remain untouched in place, appear in a separate list, and can be
restored. A separate cancellable quality check flags
images when at least 99.5% of a sample resized to fit within 256 × 256 pixels is
near black (≤5/255) or white (≥250/255), or when its Laplacian-variance
sharpness score is below 10. These are
heuristic review suggestions; intentionally dark, bright, or soft images can be
flagged, and no files are changed automatically.

The duplicate behavior is covered with generated exact, resized, rotated, and
unrelated photo fixtures. Review those results and accept the matching behavior
before running analysis across a personal library. The workspace `TestData/`
folder and real libraries have not been analyzed. Face analysis and full-library
duplicate analysis require separate explicit confirmation in the app.
Albums/ratings and release/deployment are not implemented or approved.

Run backend integration tests with `dotnet test PhotoManager.sln`; run frontend
tests from `src/PhotoManager.Web` with `npm test -- --watch=false`.
