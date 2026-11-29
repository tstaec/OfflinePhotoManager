import { DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  HostListener,
  OnInit,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { interval, startWith, switchMap, takeWhile } from 'rxjs';
import {
  DirectoryListing,
  LibraryApi,
  LibraryStatus,
  Photo,
  PhotoPage,
  ScanJob,
} from './library-api.service';

@Component({
  imports: [DatePipe],
  selector: 'app-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly api = inject(LibraryApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly library = signal<LibraryStatus | null>(null);
  protected readonly photos = signal<PhotoPage | null>(null);
  protected readonly currentPage = signal(1);
  protected readonly isLoading = signal(true);
  protected readonly isStartingScan = signal(false);
  protected readonly isScanConfirmationOpen = signal(false);
  protected readonly isLibraryPickerOpen = signal(false);
  protected readonly isBrowsingDirectories = signal(false);
  protected readonly isSelectingLibrary = signal(false);
  protected readonly currentBrowsePath = signal('/');
  protected readonly directoryListing = signal<DirectoryListing | null>(null);
  protected readonly error = signal<string | null>(null);
  protected readonly libraryError = signal<string | null>(null);
  protected readonly libraryPickerError = signal<string | null>(null);
  protected readonly scanError = signal<string | null>(null);
  protected readonly scan = signal<ScanJob | null>(null);

  ngOnInit(): void {
    this.loadPage();
    this.api
      .getStatus()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          this.library.set(status);
          if (status.latestScan?.status === 'Queued' || status.latestScan?.status === 'Running') {
            this.watchScan(status.latestScan.id);
          }
        },
        error: () =>
          this.libraryError.set(
            'Could not load library status. Check that the local API is running.',
          ),
      });
  }

  protected loadPage(page = this.currentPage()): void {
    this.isLoading.set(true);
    this.error.set(null);
    this.api
      .getPhotos(page, 60)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.photos.set(result);
          this.currentPage.set(result.page);
          this.isLoading.set(false);
        },
        error: () => {
          this.error.set('Could not load photos. Check that the local API is running.');
          this.isLoading.set(false);
        },
      });
  }

  protected startScan(): void {
    this.isScanConfirmationOpen.set(false);
    this.isStartingScan.set(true);
    this.scanError.set(null);
    this.api
      .startScan()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (job) => {
          this.scan.set(job);
          this.isStartingScan.set(false);
          this.watchScan(job.id);
        },
        error: (response: { error?: { message?: string } }) => {
          this.scanError.set(
            response.error?.message ?? 'Could not start the library scan.',
          );
          this.isStartingScan.set(false);
        },
      });
  }

  protected openLibraryPicker(): void {
    this.isLibraryPickerOpen.set(true);
    this.libraryPickerError.set(null);
    this.browseTo(this.library()?.rootPath ?? '/');
  }

  protected closeLibraryPicker(): void {
    this.isLibraryPickerOpen.set(false);
    this.libraryPickerError.set(null);
  }

  protected browseTo(path: string): void {
    this.currentBrowsePath.set(path);
    this.directoryListing.set(null);
    this.isBrowsingDirectories.set(true);
    this.libraryPickerError.set(null);
    this.api
      .browseDirectories(path)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (listing) => {
          this.directoryListing.set(listing);
          this.isBrowsingDirectories.set(false);
        },
        error: (response: {
          status?: number;
          error?: { detail?: string; message?: string };
        }) => {
          this.directoryListing.set(null);
          this.libraryPickerError.set(
            response.status === 404
              ? 'Folder browsing is missing from the running API. Restart the .NET API, then try again.'
              : response.error?.detail ??
                  response.error?.message ??
                  'Could not browse this folder. Try another location.',
          );
          this.isBrowsingDirectories.set(false);
        },
      });
  }

  protected selectCurrentLibrary(): void {
    const path = this.directoryListing()?.path;
    if (!path) return;

    this.isSelectingLibrary.set(true);
    this.libraryPickerError.set(null);
    this.api
      .selectLibrary(path)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (status) => {
          this.library.set(status);
          this.isSelectingLibrary.set(false);
          this.closeLibraryPicker();
          this.loadPage(1);
        },
        error: (response: { error?: { message?: string } }) => {
          this.libraryPickerError.set(
            response.error?.message ?? 'Could not select this folder.',
          );
          this.isSelectingLibrary.set(false);
        },
      });
  }

  protected requestScanConfirmation(): void {
    this.isScanConfirmationOpen.set(true);
    this.scanError.set(null);
  }

  protected closeScanConfirmation(): void {
    this.isScanConfirmationOpen.set(false);
  }

  protected cancelScan(): void {
    const job = this.scan();
    if (!job) return;

    this.api
      .cancelScan(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => this.scan.set(updated),
        error: () => this.scanError.set('Could not cancel the scan.'),
      });
  }

  protected previousPage(): void {
    if (this.currentPage() > 1) this.loadPage(this.currentPage() - 1);
  }

  protected nextPage(): void {
    const result = this.photos();
    if (result && this.currentPage() * result.pageSize < result.totalCount) {
      this.loadPage(this.currentPage() + 1);
    }
  }

  protected get hasPreviousPage(): boolean {
    return this.currentPage() > 1;
  }

  protected get hasNextPage(): boolean {
    const result = this.photos();
    return result !== null && this.currentPage() * result.pageSize < result.totalCount;
  }

  protected get totalPages(): number {
    const result = this.photos();
    return result ? Math.ceil(result.totalCount / result.pageSize) : 1;
  }

  protected formatFileSize(bytes: number): string {
    if (bytes < 1024) return `${bytes} B`;
    const units = ['KB', 'MB', 'GB', 'TB'];
    let size = bytes / 1024;
    let unit = 0;
    while (size >= 1024 && unit < units.length - 1) {
      size /= 1024;
      unit++;
    }
    return `${size.toFixed(size < 10 ? 1 : 0)} ${units[unit]}`;
  }

  @HostListener('window:keydown', ['$event'])
  protected onKeydown(event: KeyboardEvent): void {
    const target = event.target;
    if (
      target instanceof HTMLElement &&
      (target.isContentEditable ||
        ['INPUT', 'TEXTAREA', 'SELECT', 'BUTTON'].includes(target.tagName))
    ) {
      return;
    }

    if (event.key === 'Escape' && this.isLibraryPickerOpen()) {
      this.closeLibraryPicker();
    } else if (event.key === 'ArrowLeft' && this.hasPreviousPage) {
      event.preventDefault();
      this.previousPage();
    } else if (event.key === 'ArrowRight' && this.hasNextPage) {
      event.preventDefault();
      this.nextPage();
    }
  }

  private watchScan(id: string): void {
    interval(1500)
      .pipe(
        startWith(0),
        switchMap(() => this.api.getScan(id)),
        takeWhile((job) => job.status === 'Queued' || job.status === 'Running', true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (job) => {
          this.scan.set(job);
          if (job.status !== 'Queued' && job.status !== 'Running') {
            this.api.getStatus().subscribe((status) => this.library.set(status));
            this.loadPage(1);
          }
        },
        error: () => this.scanError.set('Could not read scan progress.'),
      });
  }
}
