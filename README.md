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
scan it; a separate confirmation is required to start a read-only scan. The
Angular app can be built with `npm run build`.

## Data and original files

- Original photos and videos remain in the configured folder. Indexing opens
  source files for reading; it does not move, rename, rewrite, or delete them.
- By default, the SQLite catalog and generated JPEG previews are stored under
  `$XDG_DATA_HOME/photo-manager` or `~/.local/share/photo-manager`. The data
  directory is restricted to the current Linux user. The selected library path
  is stored separately in `selected-library.txt`. The database stores relative
  media paths, file size and modification time, EXIF capture date when
  available, image dimensions, image SHA-256, and processing errors. Previews
  are stored separately under `thumbnails/`.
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

## Current scope

The current milestone provides read-only media indexing, metadata storage,
separate thumbnails, cancellable background scan jobs, and paginated browsing.
Visual duplicate suggestions, albums/tags/ratings, and people detection are not
implemented yet. People detection will remain disabled unless separately
approved. No full-library duplicate analysis or release/deployment has been
approved.

Run backend integration tests with `dotnet test PhotoManager.sln`; run frontend
tests from `src/PhotoManager.Web` with `npm test -- --watch=false`.
