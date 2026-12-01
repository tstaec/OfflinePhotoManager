import { DatePipe } from '@angular/common';
import {
  Component,
  DestroyRef,
  EventEmitter,
  OnInit,
  Output,
  computed,
  inject,
  signal,
} from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { interval, startWith, switchMap, takeWhile } from 'rxjs';
import {
  DirectoryListing,
  LibraryApi,
  Person,
  PhotoDateFilter,
  ReorganizationCopyError,
  ReorganizationCopyJob,
  ReorganizationPhoto,
  ReorganizationPhotoPage,
  ReorganizationPlan,
} from './library-api.service';

const pageSize = 60;

@Component({
  imports: [DatePipe],
  selector: 'app-reorganization',
  styleUrl: './reorganization.component.scss',
  templateUrl: './reorganization.component.html',
})
export class ReorganizationComponent implements OnInit {
  private readonly api = inject(LibraryApi);
  private readonly destroyRef = inject(DestroyRef);

  @Output() readonly close = new EventEmitter<void>();

  protected readonly plan = signal<ReorganizationPlan | null>(null);
  protected readonly photos = signal<ReorganizationPhotoPage | null>(null);
  protected readonly folderPaths = signal<string[]>([]);
  protected readonly selectedFolderPath = signal<string | null>(null);
  protected readonly selectedMediaItemIds = signal<string[]>([]);
  protected readonly currentPage = signal(1);
  protected readonly unassignedOnly = signal(false);
  protected readonly people = signal<Person[]>([]);
  protected readonly exactDateFilter = signal('');
  protected readonly fromDateFilter = signal('');
  protected readonly toDateFilter = signal('');
  protected readonly personFilterId = signal('');
  protected readonly mediaTypeFilter = signal<'' | 'image' | 'video'>('');
  protected readonly appliedFilter = signal<PhotoDateFilter>({});
  protected readonly filterError = signal<string | null>(null);
  protected readonly isLoadingPlan = signal(true);
  protected readonly isLoadingPhotos = signal(true);
  protected readonly isSavingPlan = signal(false);
  protected readonly isSavingAssignments = signal(false);
  protected readonly isCopyConfirmationOpen = signal(false);
  protected readonly copyConsent = signal(false);
  protected readonly targetPickerOpen = signal(false);
  protected readonly targetBrowsePath = signal('/');
  protected readonly targetDirectoryListing = signal<DirectoryListing | null>(null);
  protected readonly isBrowsingTarget = signal(false);
  protected readonly targetParentPath = signal('');
  protected readonly targetFolderName = signal('');
  protected readonly newFolderName = signal('');
  protected readonly copyJob = signal<ReorganizationCopyJob | null>(null);
  protected readonly copyErrors = signal<ReorganizationCopyError[]>([]);
  protected readonly copyErrorTotal = signal(0);
  protected readonly planError = signal<string | null>(null);
  protected readonly photosError = signal<string | null>(null);
  protected readonly copyError = signal<string | null>(null);
  protected readonly copyErrorPage = signal(1);
  protected readonly targetRoot = computed(() => {
    const parent = this.targetParentPath();
    const folderName = this.targetFolderName().trim();
    if (!parent || !folderName) return '';
    return `${parent.endsWith('/') ? parent : `${parent}/`}${folderName}`;
  });

  ngOnInit(): void {
    this.loadPlan();
    this.loadPhotos();
    this.api
      .getPeople()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({ next: (people) => this.people.set(people), error: () => undefined });
  }

  protected loadPlan(): void {
    this.isLoadingPlan.set(true);
    this.planError.set(null);
    this.api
      .getReorganizationPlan()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (plan) => {
          this.plan.set(plan);
          this.folderPaths.set(plan.folderPaths);
          if (plan.targetRoot) this.setTargetRoot(plan.targetRoot);
          if (plan.latestCopyJob) {
            this.copyJob.set(plan.latestCopyJob);
            if (this.isActiveJob(plan.latestCopyJob.status)) {
              this.watchCopyJob(plan.latestCopyJob.id);
            } else if (plan.latestCopyJob.failedCount > 0) {
              this.loadCopyErrors(plan.latestCopyJob.id);
            }
          }
          this.isLoadingPlan.set(false);
        },
        error: (response: { error?: { message?: string } }) => {
          this.planError.set(
            response.error?.message ?? 'Could not load the reorganization plan.',
          );
          this.isLoadingPlan.set(false);
        },
      });
  }

  protected loadPhotos(page = this.currentPage()): void {
    this.isLoadingPhotos.set(true);
    this.photosError.set(null);
    this.selectedMediaItemIds.set([]);
    this.api
      .getReorganizationPhotos(page, pageSize, this.unassignedOnly(), this.appliedFilter())
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          const lastPage = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
          if (page > lastPage) {
            this.loadPhotos(lastPage);
            return;
          }

          this.photos.set(result);
          this.currentPage.set(result.page);
          this.isLoadingPhotos.set(false);
        },
        error: (response: { error?: { message?: string } }) => {
          this.photosError.set(
            response.error?.message ?? 'Could not load photos for this plan.',
          );
          this.isLoadingPhotos.set(false);
        },
      });
  }

  protected setTargetParentPath(event: Event): void {
    this.targetParentPath.set((event.target as HTMLInputElement).value);
  }

  protected setTargetFolderName(event: Event): void {
    this.targetFolderName.set((event.target as HTMLInputElement).value);
  }

  protected setNewFolderName(event: Event): void {
    this.newFolderName.set((event.target as HTMLInputElement).value);
  }

  protected savePlan(folderPaths = this.folderPaths(), selectAfterSave?: string): void {
    if (!this.targetRoot()) {
      this.planError.set('Choose a parent folder and a new destination folder name.');
      return;
    }

    this.isSavingPlan.set(true);
    this.planError.set(null);
    this.api
      .saveReorganizationPlan(this.targetRoot(), folderPaths)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (saved) => {
          const currentPlan = this.plan();
          this.folderPaths.set(saved.folderPaths);
          this.plan.set({
            id: saved.id,
            targetRoot: saved.targetRoot,
            folderPaths: saved.folderPaths,
            assignedCount: currentPlan?.assignedCount ?? 0,
            totalCount: currentPlan?.totalCount ?? this.photos()?.totalCount ?? 0,
            latestCopyJob: currentPlan?.latestCopyJob ?? null,
          });
          if (selectAfterSave) this.selectedFolderPath.set(selectAfterSave);
          this.newFolderName.set('');
          this.isSavingPlan.set(false);
        },
        error: (response: { error?: { message?: string } }) => {
          this.planError.set(
            response.error?.message ?? 'Could not save this destination plan.',
          );
          this.isSavingPlan.set(false);
        },
      });
  }

  protected addFolder(): void {
    const name = this.newFolderName().trim();
    if (!name) {
      this.planError.set('Enter a folder name.');
      return;
    }

    const path = this.selectedFolderPath()
      ? `${this.selectedFolderPath()}/${name}`
      : name;
    if (this.folderPaths().includes(path)) {
      this.planError.set('That folder already exists in the tree.');
      return;
    }

    const updatedPaths = new Set(this.folderPaths());
    const segments = path.split('/');
    for (let index = 1; index <= segments.length; index++) {
      updatedPaths.add(segments.slice(0, index).join('/'));
    }
    this.savePlan([...updatedPaths], path);
  }

  protected removeFolderBranch(folderPath: string): void {
    const remaining = this.folderPaths().filter(
      (path) => path !== folderPath && !path.startsWith(`${folderPath}/`),
    );
    this.savePlan(remaining);
    if (this.selectedFolderPath() === folderPath ||
        this.selectedFolderPath()?.startsWith(`${folderPath}/`)) {
      this.selectedFolderPath.set(null);
    }
  }

  protected folderDepth(path: string): number {
    return path.split('/').length - 1;
  }

  protected folderLabel(path: string): string {
    return path.split('/').at(-1) ?? path;
  }

  protected sourceDirectory(photo: ReorganizationPhoto): string {
    const separator = photo.relativePath.lastIndexOf('/');
    return separator < 0 ? '(library root)' : photo.relativePath.slice(0, separator);
  }

  protected isSelected(mediaItemId: string): boolean {
    return this.selectedMediaItemIds().includes(mediaItemId);
  }

  protected updatePhotoSelection(mediaItemId: string, event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.selectedMediaItemIds.update((ids) =>
      checked
        ? [...new Set([...ids, mediaItemId])]
        : ids.filter((id) => id !== mediaItemId),
    );
  }

  protected updatePageSelection(event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    const pageIds = this.photos()?.items.map((photo) => photo.id) ?? [];
    this.selectedMediaItemIds.update((ids) => {
      const current = new Set(ids);
      for (const id of pageIds) {
        if (checked) current.add(id);
        else current.delete(id);
      }
      return [...current];
    });
  }

  protected isCurrentPageSelected(): boolean {
    const items = this.photos()?.items ?? [];
    return items.length > 0 && items.every((photo) => this.isSelected(photo.id));
  }

  protected updatePhotoAssignment(photo: ReorganizationPhoto, event: Event): void {
    const folderPath = (event.target as HTMLSelectElement).value || null;
    this.saveAssignments([photo.id], folderPath);
  }

  protected assignSelected(): void {
    const folderPath = this.selectedFolderPath();
    if (!folderPath) {
      this.planError.set('Select a destination folder in the tree first.');
      return;
    }

    const ids = this.selectedMediaItemIds();
    if (ids.length > 0) this.saveAssignments(ids, folderPath);
  }

  protected clearSelectedAssignments(): void {
    const ids = this.selectedMediaItemIds();
    if (ids.length > 0) this.saveAssignments(ids, null);
  }

  protected setUnassignedOnly(event: Event): void {
    this.unassignedOnly.set((event.target as HTMLInputElement).checked);
    this.loadPhotos(1);
  }

  protected updateDateFilter(
    field: 'date' | 'fromDate' | 'toDate',
    event: Event,
  ): void {
    const value = (event.target as HTMLInputElement).value;
    if (field === 'date') this.exactDateFilter.set(value);
    if (field === 'fromDate') this.fromDateFilter.set(value);
    if (field === 'toDate') this.toDateFilter.set(value);
  }

  protected updatePersonFilter(event: Event): void {
    this.personFilterId.set((event.target as HTMLSelectElement).value);
  }

  protected updateMediaTypeFilter(event: Event): void {
    this.mediaTypeFilter.set(
      (event.target as HTMLSelectElement).value as '' | 'image' | 'video',
    );
  }

  protected applyFilter(event?: Event): void {
    event?.preventDefault();
    const date = this.exactDateFilter();
    const fromDate = this.fromDateFilter();
    const toDate = this.toDateFilter();
    if (date && (fromDate || toDate)) {
      this.filterError.set('Choose one date or a date range, not both.');
      return;
    }

    if (fromDate && toDate && fromDate > toDate) {
      this.filterError.set('The start date must be on or before the end date.');
      return;
    }

    this.filterError.set(null);
    const mediaType = this.mediaTypeFilter();
    this.appliedFilter.set({
      ...(date ? { date } : {}),
      ...(fromDate ? { fromDate } : {}),
      ...(toDate ? { toDate } : {}),
      ...(this.personFilterId() ? { personId: this.personFilterId() } : {}),
      ...(mediaType ? { mediaType } : {}),
    });
    this.loadPhotos(1);
  }

  protected clearFilter(): void {
    this.exactDateFilter.set('');
    this.fromDateFilter.set('');
    this.toDateFilter.set('');
    this.personFilterId.set('');
    this.mediaTypeFilter.set('');
    this.unassignedOnly.set(false);
    this.appliedFilter.set({});
    this.filterError.set(null);
    this.loadPhotos(1);
  }

  protected previousPage(): void {
    if (this.currentPage() > 1) this.loadPhotos(this.currentPage() - 1);
  }

  protected nextPage(): void {
    if (this.currentPage() < this.totalPages) this.loadPhotos(this.currentPage() + 1);
  }

  protected previousCopyErrorPage(): void {
    const job = this.copyJob();
    if (job && this.copyErrorPage() > 1) {
      this.loadCopyErrors(job.id, this.copyErrorPage() - 1);
    }
  }

  protected nextCopyErrorPage(): void {
    const job = this.copyJob();
    if (job && this.copyErrorPage() < this.totalCopyErrorPages) {
      this.loadCopyErrors(job.id, this.copyErrorPage() + 1);
    }
  }

  protected get totalPages(): number {
    const result = this.photos();
    return result ? Math.max(1, Math.ceil(result.totalCount / result.pageSize)) : 1;
  }

  protected get totalCopyErrorPages(): number {
    return Math.max(1, Math.ceil(this.copyErrorTotal() / 20));
  }

  protected get unassignedCount(): number {
    const result = this.plan();
    return result ? Math.max(0, result.totalCount - result.assignedCount) : 0;
  }

  protected isCopyActive(): boolean {
    const status = this.copyJob()?.status;
    return status === 'Queued' || status === 'Running' || status === 'Cancelling';
  }

  protected canStartCopy(): boolean {
    return Boolean(
      this.plan()?.id &&
      this.folderPaths().length > 0 &&
      this.targetRoot() &&
      this.unassignedCount === 0 &&
      !this.isSavingPlan() &&
      !this.isSavingAssignments() &&
      !this.isCopyActive(),
    );
  }

  protected openTargetPicker(): void {
    this.targetPickerOpen.set(true);
    this.browseTargetDirectory(this.targetBrowsePath());
  }

  protected closeTargetPicker(): void {
    this.targetPickerOpen.set(false);
  }

  protected browseTargetDirectory(path: string): void {
    this.isBrowsingTarget.set(true);
    this.api
      .browseDirectories(path)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (listing) => {
          this.targetDirectoryListing.set(listing);
          this.targetBrowsePath.set(listing.path);
          this.isBrowsingTarget.set(false);
        },
        error: (response: { error?: { message?: string } }) => {
          this.planError.set(
            response.error?.message ?? 'Could not browse this destination parent folder.',
          );
          this.isBrowsingTarget.set(false);
        },
      });
  }

  protected chooseTargetParent(): void {
    this.targetParentPath.set(this.targetBrowsePath());
    this.targetPickerOpen.set(false);
  }

  protected goToParentTargetDirectory(): void {
    const parentPath = this.targetDirectoryListing()?.parentPath;
    if (parentPath) this.browseTargetDirectory(parentPath);
  }

  protected requestCopyConfirmation(): void {
    if (!this.canStartCopy()) return;
    this.copyConsent.set(false);
    this.copyError.set(null);
    this.isCopyConfirmationOpen.set(true);
  }

  protected setCopyConsent(event: Event): void {
    this.copyConsent.set((event.target as HTMLInputElement).checked);
  }

  protected closeCopyConfirmation(): void {
    this.isCopyConfirmationOpen.set(false);
    this.copyConsent.set(false);
  }

  protected confirmCopy(): void {
    if (!this.copyConsent()) return;

    this.api
      .startReorganizationCopy()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (job) => {
          this.copyJob.set(job);
          this.copyErrors.set([]);
          this.copyErrorPage.set(1);
          this.copyErrorTotal.set(0);
          this.isCopyConfirmationOpen.set(false);
          this.watchCopyJob(job.id);
        },
        error: (response: { error?: { message?: string } }) => {
          this.copyError.set(
            response.error?.message ?? 'Could not start copying this folder structure.',
          );
          this.isCopyConfirmationOpen.set(false);
        },
      });
  }

  protected cancelCopy(): void {
    const job = this.copyJob();
    if (!job || !this.isCopyActive()) return;
    this.api
      .cancelReorganizationCopy(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => this.copyJob.set(updated),
        error: (response: { error?: { message?: string } }) =>
          this.copyError.set(
            response.error?.message ?? 'Could not cancel this copy job.',
          ),
      });
  }

  protected resumeCopy(): void {
    const job = this.copyJob();
    if (!job) return;
    this.copyError.set(null);
    this.api
      .resumeReorganizationCopy(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => {
          this.copyJob.set(updated);
          this.copyErrors.set([]);
          this.copyErrorPage.set(1);
          this.copyErrorTotal.set(0);
          this.watchCopyJob(updated.id);
        },
        error: (response: { error?: { message?: string } }) =>
          this.copyError.set(
            response.error?.message ?? 'Could not resume this copy job.',
          ),
      });
  }

  protected fileSizeLabel(bytes: number): string {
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

  protected isTerminalErrorJob(): boolean {
    const status = this.copyJob()?.status;
    return status === 'CompletedWithErrors' ||
      status === 'Cancelled' ||
      status === 'Interrupted' ||
      status === 'Failed';
  }

  private setTargetRoot(path: string): void {
    const separator = path.lastIndexOf('/');
    this.targetParentPath.set(separator <= 0 ? '/' : path.slice(0, separator));
    this.targetFolderName.set(path.slice(separator + 1));
  }

  private saveAssignments(ids: string[], folderPath: string | null): void {
    this.isSavingAssignments.set(true);
    this.planError.set(null);
    this.api
      .saveReorganizationAssignments(ids, folderPath)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.selectedMediaItemIds.set([]);
          this.isSavingAssignments.set(false);
          this.loadPlan();
          this.loadPhotos();
        },
        error: (response: { error?: { message?: string } }) => {
          this.planError.set(
            response.error?.message ?? 'Could not save the selected photo assignments.',
          );
          this.isSavingAssignments.set(false);
        },
      });
  }

  private watchCopyJob(id: string): void {
    interval(1000)
      .pipe(
        startWith(0),
        switchMap(() => this.api.getReorganizationCopyJob(id)),
        takeWhile((job) => this.isActiveJob(job.status), true),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (job) => {
          this.copyJob.set(job);
          if (!this.isActiveJob(job.status) && job.failedCount > 0) {
            this.loadCopyErrors(job.id);
          }
        },
        error: (response: { error?: { message?: string } }) =>
          this.copyError.set(
            response.error?.message ?? 'Could not load copy progress.',
          ),
      });
  }

  private loadCopyErrors(id: string, page = this.copyErrorPage()): void {
    this.api
      .getReorganizationCopyErrors(id, page, 20)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.copyErrors.set(result.items);
          this.copyErrorPage.set(result.page);
          this.copyErrorTotal.set(result.totalCount);
        },
        error: () => this.copyError.set('Could not load per-file copy errors.'),
      });
  }

  private isActiveJob(status: string): boolean {
    return status === 'Queued' || status === 'Running' || status === 'Cancelling';
  }
}
