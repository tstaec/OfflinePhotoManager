# Copilot instructions

## Project goal

Build a Linux-compatible photo management application for reviewing and organizing libraries containing tens of thousands of photos. The backend is written in C#/.NET and the frontend in Angular. Unless the project establishes a different deployment model, treat it as a local web application: a .NET service provides the API and the Angular UI.

## Architecture and compatibility

- Check the existing project structure, installed SDKs, and dependency versions before choosing frameworks or adding packages. Prefer current stable .NET and Angular versions that are mutually compatible with the development environment; do not upgrade versions without a reason.
- Keep backend and frontend responsibilities clear. Put photo-library access, indexing, metadata, and duplicate matching behind backend services and expose only the operations the UI needs through typed API contracts.
- Keep potentially long-running library scans and image analysis off request-handling threads. Make indexing progress and errors visible, and design for cancellation and safe restarts.
- Support Linux paths and file-system behavior. Do not assume Windows path separators, case sensitivity, drive letters, or platform-specific image libraries.
- Use established project conventions and add focused tests for behavior being introduced or changed.

## Photo library and data safety

- The default library mode keeps original photos in their existing locations. Store the catalog, albums, ratings, tags, and other app-managed data separately; do not move, rename, modify, or delete originals as a side effect of scanning, organizing, or reviewing.
- Treat scanned paths and image metadata as untrusted input. Validate paths and avoid exposing arbitrary file-system access through the API.
- The approved local folder picker may enumerate directory names only; skip symbolic links, exclude `/proc`, `/sys`, and `/dev`, and keep scans behind their separate explicit confirmation.
- Make indexing idempotent and resilient to files being moved, becoming unavailable, or changing during a scan. Report failures rather than silently treating them as successful imports.
- Preserve original metadata. Account for EXIF orientation when displaying and analyzing images, and avoid rewriting image files to correct their display orientation.
- Generate thumbnails or other derived data separately from originals and make their storage and regeneration behavior clear.

## Duplicate detection and review

- Provide exact-duplicate detection and visual similarity matching. Similarity matching should account for resized/lower-resolution copies and rotated versions; use suitable perceptual image techniques rather than relying only on filenames, dimensions, or byte hashes.
- Treat matches as suggestions for a person to review, not as proof that files are interchangeable. Show useful comparison details such as dimensions, file size, and match rationale where available.
- Never automatically delete or overwrite photos. Any future destructive or bulk file operation must be explicit, separately confirmed, and tested to protect originals.
- Keep matching work suitable for large libraries: avoid repeatedly loading full-resolution images into memory, and make expensive analysis resumable where practical.

## Optional people detection and privacy

- People/face detection is optional and disabled by default.
- Process images locally; do not upload photos or face data to cloud services. Ask for explicit opt-in before enabling analysis.
- Do not automatically identify a person or apply a person tag without user confirmation. Keep face data and person labels under the user's control, and provide a way to remove app-generated face data and tags.

## Organization and user experience

- Support useful organization and review workflows, including folders, albums, tags, ratings, and date-based browsing.
- Make reviewing large collections efficient, including keyboard-friendly navigation and clear loading, empty, and error states.
- Keep the UI responsive while thumbnails load or background work runs. Avoid loading an entire large library into the browser at once; use paging or incremental loading.
- Clearly distinguish original files from app-managed metadata and derived previews.

## Milestones and user approval

- Work in reviewable milestones. At each approval gate below, summarize what is complete, show relevant decisions or results, and ask the user to accept or provide changes. Do not start the next gated milestone until the user approves it.
- **Before implementation:** Present the proposed architecture, storage approach, key dependencies, and initial scope. Wait for user acceptance before establishing project structure or making choices that are costly to reverse.
- **Before using a real photo library:** Demonstrate indexing and browsing with a small test library, explain what data the app stores and where, and obtain the user's approval of the library path and scan behavior. Scanning must remain read-only with respect to originals.
- **Before full-library duplicate analysis:** Demonstrate exact and visual matching on representative samples, including resized and rotated copies. Show how suggestions are reviewed and ask the user to accept the matching behavior before running analysis across the full library.
- **Before enabling people detection:** Obtain separate, explicit opt-in. Explain that processing is local, what face data is retained, and how to remove it; keep the feature disabled unless approved.
- **Before release or deployment:** Present the completed workflow, known limitations, configuration and data locations, and validation results. Obtain acceptance before treating the application as ready for the user's full collection or deployment.
- These gates do not require approval for routine, reversible implementation and testing within an already accepted milestone. Never interpret milestone approval as permission to delete, overwrite, move, or modify originals.

## Quality and change discipline

- Use the workspace `TestData/` media as local test input when implementing or validating photo/video discovery, metadata reading, thumbnailing, browsing, and other supported media workflows. Treat these files as user-provided originals: tests and development tools must not modify, move, or delete them, and must not upload them to external services.
- Keep `TestData/` out of version control. For tests that need guaranteed duplicate, rotation, or resolution cases, create small synthetic fixtures in a temporary test location rather than assuming specific relationships among the sample files.
- Make focused changes that preserve existing behavior. Follow the repository's naming, formatting, localization, and error-handling conventions.
- Validate inputs at system boundaries and surface actionable errors; do not hide failures behind empty results or success-shaped fallbacks.
- Add or update tests for relevant backend and frontend behavior. Run the smallest relevant test, lint, or build commands available, and report any validation that could not be run.
- Update documentation when changing setup, configuration, data-storage, or user-facing behavior.
