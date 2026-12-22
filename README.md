# Offline Photo Manager

<img src="src/OfflinePhotoManager.Web/public/icon.svg" alt="Offline Photo Manager icon" width="64" align="right">

A local, offline photo manager for Linux for reviewing and organizing large
photo libraries. An ASP.NET Core API (.NET 10) serves an Angular UI and a SQLite
catalog; nothing is uploaded anywhere and originals are never modified.

## Setup

Requirements:

- .NET 10 SDK
- Node.js 24 (see `.nvmrc`) and npm

```sh
git clone <repository-url> OfflinePhotoManager
cd OfflinePhotoManager
dotnet restore OfflinePhotoManager.sln
(cd src/OfflinePhotoManager.Web && npm install)
```

Optionally verify the setup:

```sh
dotnet test OfflinePhotoManager.sln
(cd src/OfflinePhotoManager.Web && npm test -- --watch=false)
```

## Run locally

Start the API and Angular UI together from the repository root:

```sh
./start.sh
```

Press **Ctrl+C** to stop both services.

Open the local URL printed by Angular. Its development proxy forwards `/api`
requests to the local .NET service. The **Photos** view is the home page; open
**Checks & tools** for quality and duplicate review, optional people detection,
and reorganization. Use the **Library** menu to browse folders and select a
library. The picker lists directories only, skips symbolic links, and excludes
`/proc`, `/sys`, and `/dev`. The selected path is stored in
`selected-library.txt` under the app data directory. Selecting a folder does not
scan it; a separate confirmation is required to start a read-only scan. Normal
scans skip files whose size and modification time match a complete catalog
entry. Enable full verification in the confirmation dialog to re-read and
rebuild every supported file; use this when content may have changed without
changing either metadata value. The Angular app can be built with `npm run build`.

## Deploying on Linux ARM64

Build the self-contained API on a machine with the .NET 10 SDK, and build the
Angular production bundle with Node.js 24:

```sh
dotnet publish src/OfflinePhotoManager.Api -c Release -r linux-arm64 --self-contained true -o /tmp/offline-photo-manager-arm64
(cd src/OfflinePhotoManager.Web && npm ci && npm run build)
mkdir -p /tmp/offline-photo-manager-arm64/wwwroot
cp -a src/OfflinePhotoManager.Web/dist/offline-photo-manager-web/browser/. /tmp/offline-photo-manager-arm64/wwwroot/
```

When `wwwroot/index.html` is present, the API serves the Angular UI and its
assets from the same origin. A Raspberry Pi does not need the .NET runtime
installed for a self-contained publish. Keep the catalog under the service
user's private app-data directory, separate from the original media.

The API has no built-in authentication or TLS; every mapped API operation is
available to clients that can reach its listening address. Expose it only on a
trusted network and never forward its port to the public internet. OpenCvSharp
native runtimes are selected by target RID: Ubuntu 24.04 x64 for x64 builds and
the portable headless ARM64 runtime for Raspberry Pi builds. Deployment does not
select or scan a photo library; review the configured path and scan confirmation
separately.

## Data and original files

- Catalogs created before the rename live in `~/.local/share/photo-manager`;
  that directory is still used if the new one does not exist.
- Only one API instance can use a catalog at a time. The API holds
  `catalog.lock` in the data directory until it stops; a second instance
  refuses to start rather than interrupting the first instance's jobs.
- Original photos and videos remain in the configured folder. Indexing opens
  source files for reading; it does not move, rename, rewrite, or delete them.
- By default, the SQLite catalog and generated JPEG previews are stored under
  `$XDG_DATA_HOME/offline-photo-manager` or `~/.local/share/offline-photo-manager`. The data
  directory is restricted to the current Linux user. The selected library path
  is stored separately in `selected-library.txt`. The database stores relative
  media paths, file size and modification time, EXIF capture date when
  available, image dimensions, image SHA-256, optional visual signatures,
  duplicate-analysis jobs and review decisions, photo-quality check jobs and
  findings, optional face locations and embeddings, person names and photo
  assignments, reorganization plans and assignments, copy-job progress, and
  processing errors. Previews are stored separately under `thumbnails/`;
  optional face-analysis models are stored under `people-models/`.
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

## Reorganizing a library

The **Reorganize** workspace reviews indexed photos and videos in pages, showing
their current directory and available metadata. Create a destination tree and
assign each item to a folder; copying is unavailable while any indexed item is
unassigned. The draft tree and assignments are stored in the local catalog
database, not in the original files.

Choose a new destination folder under an existing parent directory. The API
rejects targets inside or above the selected library, targets overlapping app
data, unsafe paths, symbolic links, and destination folders that already exist.
The output tree is not created until **Copy to new structure** is confirmed in
the warning dialog. The job copies source bytes unchanged and sets each copy's
modification time to the original's; originals remain in place and are never
renamed, rewritten, overwritten, or deleted. Existing XMP sidecars next to an
original (`photo.xmp` or `photo.jpg.xmp`) are copied alongside it. Duplicate
filenames within a destination folder get numbered suffixes.

Before a job starts (and again when it resumes), the API checks that the
destination volume has enough free space for the files plus a small margin, and
that no file or folder name exceeds 255 bytes or full path 4096 bytes. Failed
checks are reported instead of starting the copy. Sidecar sizes are not
included in the space estimate beyond that margin.

Copying runs in a background job with progress and per-file errors. Cancelling
or restarting the app leaves completed destination files in place; the job can
be resumed to continue or retry failed files. Review the selected library and
destination carefully before confirming: the copy can take a long time and
needs enough additional disk space for the new structure.

## Optional people detection

People detection is disabled until you explicitly opt in from the app. It
processes indexed images locally, and downloads two SHA-256-verified OpenCV Zoo
models (about 37 MB) into the app data directory when first started. Photos and
face data are not uploaded. Face locations and biometric embeddings are kept in
the local catalog; names are only added by you, and similar-face suggestions
never assign a name automatically. You can remove face data, names, and photo
assignments from the catalog at any time.

Writing person information to image metadata is off by default. Enable the
checkbox in the People section to write the assigned names to an `.xmp`
sidecar next to the original every time a face is assigned (the setting is
remembered in the browser), preserving unrelated XMP data;
the original image is never rewritten. Removing local people data does not
remove or change existing XMP sidecars. Face analysis uses the Ubuntu 24.04 x64
runtime for x64 builds and the portable headless OpenCvSharp 5 runtime on
Raspberry Pi. The ARM64 runtime and DNN preprocessing have been verified on
Debian 13, but model inference and performance on the Pi have not been tested.
On Ubuntu 24.04 x64, install the native Tesseract dependency with
`sudo apt install libtesseract5` before running face analysis. People detection
still requires its separate explicit opt-in, and model files are downloaded
locally only when analysis is started.

## Current scope

The current milestone provides read-only media indexing, metadata storage,
separate thumbnails, cancellable background scan jobs with incremental rescans,
paginated browsing, and optional locally processed people detection with
user-assigned names, person filtering, and explicit XMP-sidecar export.
The Reorganize workspace supports a manually defined destination tree,
persistent photo/video assignments, and an explicitly confirmed byte-for-byte
copy of active indexed media to a new, non-overlapping destination. Items
marked for deletion are excluded; originals are preserved.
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

Run backend integration tests with `dotnet test OfflinePhotoManager.sln`; run frontend
tests from `src/OfflinePhotoManager.Web` with `npm test -- --watch=false`.

## License

Released under the [MIT License](LICENSE).
