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
  DuplicateAnalysisJob,
  DuplicateSuggestion,
  DuplicateSuggestionPage,
  LibraryApi,
  LibraryStatus,
  Photo,
  PhotoDateFilter,
  PhotoPage,
  PeopleAnalysisJob,
  PeopleFace,
  PeopleFacePage,
  Person,
  QualityAnalysisJob,
  QualityIssue,
  QualityIssuePage,
  ScanJob,
  SimilarFaces,
} from './library-api.service';
import { ReorganizationComponent } from './reorganization.component';

const browserDisplayableExtensions = new Set([
  '.jpg',
  '.jpeg',
  '.png',
  '.gif',
  '.webp',
  '.bmp',
]);

type PhotoPreview = Pick<
  Photo,
  'fileName' | 'relativePath' | 'width' | 'height' | 'thumbnailUrl' | 'originalUrl'
>;

@Component({
  imports: [DatePipe, ReorganizationComponent],
  selector: 'app-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App implements OnInit {
  private readonly api = inject(LibraryApi);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly library = signal<LibraryStatus | null>(null);
  protected readonly photos = signal<PhotoPage | null>(null);
  protected readonly selectedPhoto = signal<PhotoPreview | null>(null);
  protected readonly exactDateFilter = signal('');
  protected readonly fromDateFilter = signal('');
  protected readonly toDateFilter = signal('');
  protected readonly personFilterId = signal('');
  protected readonly mediaTypeFilter = signal<'' | 'image' | 'video'>('');
  protected readonly appliedDateFilter = signal<PhotoDateFilter>({});
  protected readonly dateFilterError = signal<string | null>(null);
  protected readonly viewingMarkedForDeletion = signal(false);
  protected readonly updatingPhotoId = signal<string | null>(null);
  protected readonly collectionActionError = signal<string | null>(null);
  protected readonly currentPage = signal(1);
  protected readonly isLoading = signal(true);
  protected readonly isStartingScan = signal(false);
  protected readonly isScanConfirmationOpen = signal(false);
  protected readonly forceFullVerification = signal(false);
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
  protected readonly duplicateAnalysis = signal<DuplicateAnalysisJob | null>(null);
  protected readonly duplicateSuggestions = signal<DuplicateSuggestionPage | null>(null);
  protected readonly duplicatePage = signal(1);
  protected readonly isStartingDuplicateAnalysis = signal(false);
  protected readonly isDuplicateConfirmationOpen = signal(false);
  protected readonly duplicateAnalysisConsent = signal(false);
  protected readonly isLoadingDuplicateSuggestions = signal(false);
  protected readonly duplicateError = signal<string | null>(null);
  protected readonly reviewingSuggestionId = signal<string | null>(null);
  protected readonly qualityAnalysis = signal<QualityAnalysisJob | null>(null);
  protected readonly qualityIssues = signal<QualityIssuePage | null>(null);
  protected readonly qualityPage = signal(1);
  protected readonly isStartingQualityAnalysis = signal(false);
  protected readonly isQualityConfirmationOpen = signal(false);
  protected readonly qualityAnalysisConsent = signal(false);
  protected readonly isLoadingQualityIssues = signal(false);
  protected readonly qualityError = signal<string | null>(null);
  protected readonly peopleAnalysis = signal<PeopleAnalysisJob | null>(null);
  protected readonly peopleFaces = signal<PeopleFacePage | null>(null);
  protected readonly peoplePage = signal(1);
  protected readonly people = signal<Person[]>([]);
  protected readonly selectedPersonId = signal('');
  protected readonly newPersonName = signal('');
  protected readonly isLoadingPeople = signal(false);
  protected readonly isCreatingPerson = signal(false);
  protected readonly isStartingPeopleAnalysis = signal(false);
  protected readonly isPeopleConfirmationOpen = signal(false);
  protected readonly peopleAnalysisConsent = signal(false);
  protected readonly isLoadingPeopleFaces = signal(false);
  protected readonly peopleError = signal<string | null>(null);
  protected readonly similarFaceSeedId = signal<string | null>(null);
  protected readonly similarFaces = signal<SimilarFaces | null>(null);
  protected readonly findingSimilarFaces = signal(false);
  protected readonly assigningFaceId = signal<string | null>(null);
  protected readonly isPeopleDataRemovalOpen = signal(false);
  protected readonly peopleDataRemovalConsent = signal(false);
  protected readonly isClearingPeopleData = signal(false);
  protected readonly autoWriteXmp = signal(
    localStorage.getItem('autoWriteXmp') === 'true',
  );
  protected readonly xmpExportPhotoId = signal<string | null>(null);
  protected readonly xmpExportMessage = signal<string | null>(null);
  protected readonly showingChecks = signal(false);
  protected readonly showingReorganization = signal(false);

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
          if (status.latestDuplicateAnalysis) {
            this.duplicateAnalysis.set(status.latestDuplicateAnalysis);
            if (
              status.latestDuplicateAnalysis.status === 'Queued' ||
              status.latestDuplicateAnalysis.status === 'Running'
            ) {
              this.watchDuplicateAnalysis(status.latestDuplicateAnalysis.id);
            } else if (status.latestDuplicateAnalysis.status === 'Completed') {
              this.loadDuplicateSuggestions(1);
            }
          }
          if (status.latestQualityAnalysis) {
            this.qualityAnalysis.set(status.latestQualityAnalysis);
            if (
              status.latestQualityAnalysis.status === 'Queued' ||
              status.latestQualityAnalysis.status === 'Running'
            ) {
              this.watchQualityAnalysis(status.latestQualityAnalysis.id);
            } else if (status.latestQualityAnalysis.status === 'Completed') {
              this.loadQualityIssues(1);
            }
          }
          if (status.latestPeopleAnalysis) {
            this.peopleAnalysis.set(status.latestPeopleAnalysis);
            if (
              status.latestPeopleAnalysis.status === 'Queued' ||
              status.latestPeopleAnalysis.status === 'Running'
            ) {
              this.watchPeopleAnalysis(status.latestPeopleAnalysis.id);
            }
          }
          if (status.isConfigured) {
            this.loadPeopleFaces(1);
            this.loadPeople();
          }
        },
        error: () =>
          this.libraryError.set(
            'Could not load library status. Check that the local API is running.',
          ),
      });
  }

  protected openReorganization(): void {
    this.showingChecks.set(true);
    this.showingReorganization.set(true);
  }

  protected closeReorganization(): void {
    this.showingReorganization.set(false);
  }

  protected openChecks(): void {
    this.selectedPhoto.set(null);
    this.showingChecks.set(true);
    this.showingReorganization.set(false);
  }

  protected openPhotos(): void {
    this.selectedPhoto.set(null);
    this.showingChecks.set(false);
    this.showingReorganization.set(false);
  }

  protected loadPage(page = this.currentPage()): void {
    this.isLoading.set(true);
    this.error.set(null);
    const request = this.viewingMarkedForDeletion()
      ? this.api.getMarkedForDeletionPhotos(page, 60, this.appliedDateFilter())
      : this.api.getPhotos(page, 60, this.appliedDateFilter());
    request
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          const lastPage = Math.max(1, Math.ceil(result.totalCount / result.pageSize));
          if (page > lastPage) {
            this.loadPage(lastPage);
            return;
          }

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

  protected toggleMarkedForDeletion(): void {
    this.viewingMarkedForDeletion.update((viewing) => !viewing);
    this.selectedPhoto.set(null);
    this.loadPage(1);
  }

  protected markForDeletion(id: string): void {
    this.updatePhotoDeletionMark(id, true);
  }

  protected restorePhoto(id: string): void {
    this.updatePhotoDeletionMark(id, false);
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

  protected updateMediaTypeFilter(event: Event): void {
    this.mediaTypeFilter.set(
      (event.target as HTMLSelectElement).value as '' | 'image' | 'video',
    );
  }

  protected updatePersonFilter(event: Event): void {
    this.personFilterId.set((event.target as HTMLSelectElement).value);
  }

  protected applyDateFilter(event?: Event): void {
    event?.preventDefault();
    const date = this.exactDateFilter();
    const fromDate = this.fromDateFilter();
    const toDate = this.toDateFilter();
    if (date && (fromDate || toDate)) {
      this.dateFilterError.set('Choose one date or a date range, not both.');
      return;
    }

    if (fromDate && toDate && fromDate > toDate) {
      this.dateFilterError.set('The start date must be on or before the end date.');
      return;
    }

    this.dateFilterError.set(null);
    this.appliedDateFilter.set({
      ...(date ? { date } : {}),
      ...(fromDate ? { fromDate } : {}),
      ...(toDate ? { toDate } : {}),
      ...(this.personFilterId() ? { personId: this.personFilterId() } : {}),
      ...(this.mediaTypeFilter() ? { mediaType: this.mediaTypeFilter() as 'image' | 'video' } : {}),
    });
    this.loadPage(1);
  }

  protected clearDateFilter(): void {
    this.exactDateFilter.set('');
    this.fromDateFilter.set('');
    this.toDateFilter.set('');
    this.personFilterId.set('');
    this.mediaTypeFilter.set('');
    this.appliedDateFilter.set({});
    this.dateFilterError.set(null);
    this.loadPage(1);
  }

  protected startScan(): void {
    this.isScanConfirmationOpen.set(false);
    this.isStartingScan.set(true);
    this.scanError.set(null);
    this.api
      .startScan(this.forceFullVerification())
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
          this.viewingMarkedForDeletion.set(false);
          this.exactDateFilter.set('');
          this.fromDateFilter.set('');
          this.toDateFilter.set('');
          this.personFilterId.set('');
          this.appliedDateFilter.set({});
          this.dateFilterError.set(null);
          this.duplicateAnalysis.set(status.latestDuplicateAnalysis);
          this.qualityAnalysis.set(status.latestQualityAnalysis);
          this.peopleAnalysis.set(status.latestPeopleAnalysis);
          this.duplicateSuggestions.set(null);
          this.qualityIssues.set(null);
          this.peopleFaces.set(null);
          this.similarFaces.set(null);
          this.duplicatePage.set(1);
          this.qualityPage.set(1);
          this.isSelectingLibrary.set(false);
          this.closeLibraryPicker();
          this.loadPage(1);
          this.loadPeople();
          if (status.latestQualityAnalysis?.status === 'Completed') {
            this.loadQualityIssues(1);
          } else if (
            status.latestQualityAnalysis?.status === 'Queued' ||
            status.latestQualityAnalysis?.status === 'Running'
          ) {
            this.watchQualityAnalysis(status.latestQualityAnalysis.id);
          }
          if (
            status.latestPeopleAnalysis?.status === 'Queued' ||
            status.latestPeopleAnalysis?.status === 'Running'
          ) {
            this.watchPeopleAnalysis(status.latestPeopleAnalysis.id);
          }
          this.loadPeopleFaces(1);
        },
        error: (response: { error?: { message?: string } }) => {
          this.libraryPickerError.set(
            response.error?.message ?? 'Could not select this folder.',
          );
          this.isSelectingLibrary.set(false);
        },
      });
  }

  protected openPhoto(photo: Photo): void {
    if (photo.mediaType === 'image' && (photo.originalUrl || photo.thumbnailUrl)) {
      this.selectedPhoto.set(photo);
    }
  }

  protected openSimilarPhoto(face: PeopleFace): void {
    if (face.photo.originalUrl || face.photo.thumbnailUrl) {
      this.selectedPhoto.set(face.photo);
    }
  }

  protected closePhoto(): void {
    this.selectedPhoto.set(null);
  }

  protected getEnlargedPhotoUrl(photo: PhotoPreview): string | null {
    const extension = photo.fileName.slice(photo.fileName.lastIndexOf('.')).toLowerCase();
    return photo.originalUrl && browserDisplayableExtensions.has(extension)
      ? photo.originalUrl
      : photo.thumbnailUrl;
  }

  protected requestScanConfirmation(): void {
    this.isScanConfirmationOpen.set(true);
    this.forceFullVerification.set(false);
    this.scanError.set(null);
  }

  protected closeScanConfirmation(): void {
    this.isScanConfirmationOpen.set(false);
  }

  protected updateFullVerification(event: Event): void {
    this.forceFullVerification.set(
      (event.target as HTMLInputElement).checked,
    );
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

  protected requestDuplicateAnalysisConfirmation(): void {
    this.isDuplicateConfirmationOpen.set(true);
    this.duplicateAnalysisConsent.set(false);
    this.duplicateError.set(null);
  }

  protected closeDuplicateAnalysisConfirmation(): void {
    this.isDuplicateConfirmationOpen.set(false);
    this.duplicateAnalysisConsent.set(false);
  }

  protected updateDuplicateAnalysisConsent(event: Event): void {
    this.duplicateAnalysisConsent.set(
      (event.target as HTMLInputElement).checked,
    );
  }

  protected startDuplicateAnalysis(): void {
    this.isDuplicateConfirmationOpen.set(false);
    this.isStartingDuplicateAnalysis.set(true);
    this.duplicateError.set(null);
    this.duplicateSuggestions.set(null);
    this.api
      .startDuplicateAnalysis()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (job) => {
          this.duplicateAnalysis.set(job);
          this.isStartingDuplicateAnalysis.set(false);
          this.watchDuplicateAnalysis(job.id);
        },
        error: (response: { error?: { message?: string } }) => {
          this.duplicateError.set(
            response.error?.message ?? 'Could not start duplicate analysis.',
          );
          this.isStartingDuplicateAnalysis.set(false);
        },
      });
  }

  protected cancelDuplicateAnalysis(): void {
    const job = this.duplicateAnalysis();
    if (!job) return;

    this.api
      .cancelDuplicateAnalysis(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => this.duplicateAnalysis.set(updated),
        error: () => this.duplicateError.set('Could not cancel duplicate analysis.'),
      });
  }

  protected loadDuplicateSuggestions(page = this.duplicatePage()): void {
    const job = this.duplicateAnalysis();
    if (!job || job.status !== 'Completed') return;

    this.isLoadingDuplicateSuggestions.set(true);
    this.duplicateError.set(null);
    this.api
      .getDuplicateSuggestions(job.id, page, 30)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.duplicateSuggestions.set(result);
          this.duplicatePage.set(result.page);
          this.isLoadingDuplicateSuggestions.set(false);
        },
        error: () => {
          this.duplicateError.set('Could not load duplicate suggestions.');
          this.isLoadingDuplicateSuggestions.set(false);
        },
      });
  }

  protected reviewSuggestion(
    suggestion: DuplicateSuggestion,
    decision: 'Duplicate' | 'NotDuplicate',
  ): void {
    this.reviewingSuggestionId.set(suggestion.id);
    this.duplicateError.set(null);
    this.api
      .reviewDuplicateSuggestion(suggestion.id, decision)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          const currentPage = this.duplicateSuggestions();
          if (currentPage) {
            this.duplicateSuggestions.set({
              ...currentPage,
              items: currentPage.items.map((item) =>
                item.id === suggestion.id
                  ? { ...item, reviewDecision: result.decision }
                  : item,
              ),
            });
          }
          this.reviewingSuggestionId.set(null);
        },
        error: () => {
          this.duplicateError.set('Could not save your duplicate review.');
          this.reviewingSuggestionId.set(null);
        },
      });
  }

  protected requestQualityAnalysisConfirmation(): void {
    this.isQualityConfirmationOpen.set(true);
    this.qualityAnalysisConsent.set(false);
    this.qualityError.set(null);
  }

  protected closeQualityAnalysisConfirmation(): void {
    this.isQualityConfirmationOpen.set(false);
    this.qualityAnalysisConsent.set(false);
  }

  protected updateQualityAnalysisConsent(event: Event): void {
    this.qualityAnalysisConsent.set(
      (event.target as HTMLInputElement).checked,
    );
  }

  protected startQualityAnalysis(): void {
    this.isQualityConfirmationOpen.set(false);
    this.isStartingQualityAnalysis.set(true);
    this.qualityError.set(null);
    this.qualityIssues.set(null);
    this.api
      .startQualityAnalysis()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (job) => {
          this.qualityAnalysis.set(job);
          this.isStartingQualityAnalysis.set(false);
          this.watchQualityAnalysis(job.id);
        },
        error: (response: { error?: { message?: string } }) => {
          this.qualityError.set(
            response.error?.message ?? 'Could not start photo quality analysis.',
          );
          this.isStartingQualityAnalysis.set(false);
        },
      });
  }

  protected cancelQualityAnalysis(): void {
    const job = this.qualityAnalysis();
    if (!job) return;

    this.api
      .cancelQualityAnalysis(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => this.qualityAnalysis.set(updated),
        error: () => this.qualityError.set('Could not cancel the photo quality check.'),
      });
  }

  protected loadQualityIssues(page = this.qualityPage()): void {
    const job = this.qualityAnalysis();
    if (!job || job.status !== 'Completed') return;

    this.isLoadingQualityIssues.set(true);
    this.qualityError.set(null);
    this.api
      .getQualityIssues(job.id, page, 30)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.qualityIssues.set(result);
          this.qualityPage.set(result.page);
          this.isLoadingQualityIssues.set(false);
        },
        error: () => {
          this.qualityError.set('Could not load photo quality results.');
          this.isLoadingQualityIssues.set(false);
        },
      });
  }

  protected formatQualityIssue(issue: QualityIssue): string {
    if (issue.issueType === 'VeryBlurry') {
      return `Very blurry · sharpness score ${issue.metricValue.toFixed(2)}`;
    }

    const tone = issue.issueType === 'NearlyWhite' ? 'white' : 'black';
    return `Nearly ${tone} · ${(issue.metricValue * 100).toFixed(1)}% of sampled pixels`;
  }

  protected get hasPreviousQualityPage(): boolean {
    return this.qualityPage() > 1;
  }

  protected get hasNextQualityPage(): boolean {
    const result = this.qualityIssues();
    return result !== null && this.qualityPage() * result.pageSize < result.totalCount;
  }

  protected get totalQualityPages(): number {
    const result = this.qualityIssues();
    return result ? Math.ceil(result.totalCount / result.pageSize) : 1;
  }

  protected requestPeopleAnalysisConfirmation(): void {
    this.isPeopleConfirmationOpen.set(true);
    this.peopleAnalysisConsent.set(false);
    this.peopleError.set(null);
  }

  protected closePeopleAnalysisConfirmation(): void {
    this.isPeopleConfirmationOpen.set(false);
    this.peopleAnalysisConsent.set(false);
  }

  protected updatePeopleAnalysisConsent(event: Event): void {
    this.peopleAnalysisConsent.set(
      (event.target as HTMLInputElement).checked,
    );
  }

  protected startPeopleAnalysis(): void {
    if (!this.peopleAnalysisConsent()) return;

    this.isPeopleConfirmationOpen.set(false);
    this.isStartingPeopleAnalysis.set(true);
    this.peopleError.set(null);
    this.similarFaces.set(null);
    this.api
      .startPeopleAnalysis(true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (job) => {
          this.peopleAnalysis.set(job);
          this.isStartingPeopleAnalysis.set(false);
          this.watchPeopleAnalysis(job.id);
        },
        error: (response: { error?: { message?: string } }) => {
          this.peopleError.set(
            response.error?.message ?? 'Could not start local people detection.',
          );
          this.isStartingPeopleAnalysis.set(false);
        },
      });
  }

  protected cancelPeopleAnalysis(): void {
    const job = this.peopleAnalysis();
    if (!job) return;

    this.api
      .cancelPeopleAnalysis(job.id)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (updated) => this.peopleAnalysis.set(updated),
        error: () => this.peopleError.set('Could not cancel people detection.'),
      });
  }

  protected loadPeopleFaces(page = this.peoplePage()): void {
    this.isLoadingPeopleFaces.set(true);
    this.peopleError.set(null);
    this.api
      .getLatestDetectedFaces(page, 30)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.peopleFaces.set(result);
          this.peoplePage.set(result.page);
          this.isLoadingPeopleFaces.set(false);
        },
        error: () => {
          this.peopleError.set('Could not load detected faces.');
          this.isLoadingPeopleFaces.set(false);
        },
      });
  }

  protected loadPeople(): void {
    this.isLoadingPeople.set(true);
    this.api
      .getPeople()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.people.set(result);
          if (!result.some((person) => person.id === this.selectedPersonId())) {
            this.selectPerson('');
          }
          this.isLoadingPeople.set(false);
        },
        error: () => {
          this.peopleError.set('Could not load saved people.');
          this.isLoadingPeople.set(false);
        },
      });
  }

  protected updateSelectedPerson(event: Event): void {
    this.selectPerson((event.target as HTMLSelectElement).value);
  }

  private selectPerson(personId: string): void {
    if (this.selectedPersonId() === personId) return;

    this.selectedPersonId.set(personId);
    this.similarFaces.set(null);
    this.similarFaceSeedId.set(null);
  }

  protected updateNewPersonName(event: Event): void {
    this.newPersonName.set((event.target as HTMLInputElement).value);
  }

  protected createPerson(event?: Event): void {
    event?.preventDefault();
    const name = this.newPersonName().trim();
    if (!name || this.isCreatingPerson()) return;

    this.isCreatingPerson.set(true);
    this.peopleError.set(null);
    this.api
      .createPerson(name)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (person) => {
          this.people.update((people) => [...people, person].sort((a, b) =>
            a.name.localeCompare(b.name),
          ));
          this.selectPerson(person.id);
          this.newPersonName.set('');
          this.isCreatingPerson.set(false);
        },
        error: (response: { error?: { message?: string } }) => {
          this.peopleError.set(
            response.error?.message ?? 'Could not create this person.',
          );
          this.isCreatingPerson.set(false);
        },
      });
  }

  protected assignFace(faceId: string): void {
    const photoId = this.peopleFaces()?.items.find((face) => face.id === faceId)?.photo.id;
    this.saveFaceAssignment(faceId, photoId ?? null, false);
  }

  protected assignSimilarFace(face: PeopleFace): void {
    this.saveFaceAssignment(face.id, face.photo.id, true);
  }

  private saveFaceAssignment(
    faceId: string,
    photoId: string | null,
    removeFromSimilarFaces: boolean,
  ): void {
    const personId = this.selectedPersonId();
    if (!personId) return;

    this.assigningFaceId.set(faceId);
    this.peopleError.set(null);
    this.api
      .assignFaceToPerson(faceId, personId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          if (removeFromSimilarFaces) {
            this.similarFaces.update((result) =>
              result
                ? { ...result, items: result.items.filter((match) => match.id !== faceId) }
                : result,
            );
          }
          this.assigningFaceId.set(null);
          this.loadPeople();
          if (this.autoWriteXmp() && photoId) this.exportPeopleToXmp(photoId);
        },
        error: () => {
          this.peopleError.set('Could not assign this photo to the selected person.');
          this.assigningFaceId.set(null);
        },
      });
  }

  protected findSimilarFaces(face: PeopleFace): void {
    const personId = this.selectedPersonId() || null;
    this.findingSimilarFaces.set(true);
    this.similarFaceSeedId.set(face.id);
    this.similarFaces.set(null);
    this.peopleError.set(null);
    this.api
      .findSimilarFaces(face.id, personId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          if ((this.selectedPersonId() || null) === personId) {
            this.similarFaces.set(result);
          }
          this.findingSimilarFaces.set(false);
        },
        error: () => {
          this.peopleError.set('Could not find similar faces.');
          this.findingSimilarFaces.set(false);
        },
      });
  }

  protected get hasPreviousPeoplePage(): boolean {
    return this.peoplePage() > 1;
  }

  protected get hasNextPeoplePage(): boolean {
    const result = this.peopleFaces();
    return result !== null && this.peoplePage() * result.pageSize < result.totalCount;
  }

  protected get totalPeoplePages(): number {
    const result = this.peopleFaces();
    return result ? Math.ceil(result.totalCount / result.pageSize) : 1;
  }

  protected requestPeopleDataRemoval(): void {
    this.isPeopleDataRemovalOpen.set(true);
    this.peopleDataRemovalConsent.set(false);
  }

  protected closePeopleDataRemoval(): void {
    this.isPeopleDataRemovalOpen.set(false);
    this.peopleDataRemovalConsent.set(false);
  }

  protected updatePeopleDataRemovalConsent(event: Event): void {
    this.peopleDataRemovalConsent.set(
      (event.target as HTMLInputElement).checked,
    );
  }

  protected clearPeopleData(): void {
    if (!this.peopleDataRemovalConsent()) return;

    this.isClearingPeopleData.set(true);
    this.peopleError.set(null);
    this.api
      .clearPeopleData(true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.people.set([]);
          this.selectedPersonId.set('');
          this.personFilterId.set('');
          this.peopleFaces.set({
            items: [],
            page: 1,
            pageSize: 30,
            totalCount: 0,
          });
          this.similarFaces.set(null);
          this.appliedDateFilter.update(({ date, fromDate, toDate }) => ({
            ...(date ? { date } : {}),
            ...(fromDate ? { fromDate } : {}),
            ...(toDate ? { toDate } : {}),
          }));
          this.closePeopleDataRemoval();
          this.isClearingPeopleData.set(false);
          this.loadPage(1);
        },
        error: (response: { error?: { message?: string } }) => {
          this.peopleError.set(
            response.error?.message ?? 'Could not remove saved face data.',
          );
          this.isClearingPeopleData.set(false);
        },
      });
  }

  protected updateAutoWriteXmp(event: Event): void {
    const enabled = (event.target as HTMLInputElement).checked;
    this.autoWriteXmp.set(enabled);
    localStorage.setItem('autoWriteXmp', String(enabled));
  }

  private exportPeopleToXmp(photoId: string): void {
    this.xmpExportPhotoId.set(photoId);
    this.xmpExportMessage.set(null);
    this.peopleError.set(null);
    this.api
      .exportPeopleToXmp(photoId, true)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.xmpExportMessage.set(
            `Wrote ${result.personNames.join(', ')} to ${result.relativeSidecarPath}.`,
          );
          this.xmpExportPhotoId.set(null);
        },
        error: (response: { error?: { detail?: string; message?: string } }) => {
          this.peopleError.set(
            response.error?.detail ??
              response.error?.message ??
              'Could not write an XMP sidecar.',
          );
          this.xmpExportPhotoId.set(null);
        },
      });
  }

  protected get hasPreviousDuplicatePage(): boolean {
    return this.duplicatePage() > 1;
  }

  protected get hasNextDuplicatePage(): boolean {
    const result = this.duplicateSuggestions();
    return result !== null && this.duplicatePage() * result.pageSize < result.totalCount;
  }

  protected get totalDuplicatePages(): number {
    const result = this.duplicateSuggestions();
    return result ? Math.ceil(result.totalCount / result.pageSize) : 1;
  }

  protected formatMatchReason(suggestion: DuplicateSuggestion): string {
    return suggestion.matchType === 'Exact'
      ? 'Exact copy · matching SHA-256'
      : `Visual match · ${suggestion.hammingDistance}/63 hash distance (≤ ${this.duplicateAnalysis()?.maximumVisualDistance ?? 4})`;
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
    if (event.key === 'Escape') {
      if (this.selectedPhoto()) {
        this.closePhoto();
      } else if (this.isLibraryPickerOpen()) {
        this.closeLibraryPicker();
      }

      return;
    }

    const target = event.target;
    if (
      target instanceof HTMLElement &&
      (target.isContentEditable ||
        ['INPUT', 'TEXTAREA', 'SELECT', 'BUTTON'].includes(target.tagName))
    ) {
      return;
    }

    if (event.key === 'ArrowLeft' && this.hasPreviousPage) {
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

  private watchDuplicateAnalysis(id: string): void {
    interval(1500)
      .pipe(
        startWith(0),
        switchMap(() => this.api.getDuplicateAnalysis(id)),
        takeWhile(
          (job) => job.status === 'Queued' || job.status === 'Running',
          true,
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (job) => {
          this.duplicateAnalysis.set(job);
          if (job.status !== 'Queued' && job.status !== 'Running') {
            this.api.getStatus().subscribe((status) => this.library.set(status));
            if (job.status === 'Completed') {
              this.loadDuplicateSuggestions();
            }
          }
        },
        error: () => this.duplicateError.set('Could not read duplicate analysis progress.'),
      });
  }

  private watchQualityAnalysis(id: string): void {
    interval(1500)
      .pipe(
        startWith(0),
        switchMap(() => this.api.getQualityAnalysis(id)),
        takeWhile(
          (job) => job.status === 'Queued' || job.status === 'Running',
          true,
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (job) => {
          this.qualityAnalysis.set(job);
          if (job.status !== 'Queued' && job.status !== 'Running') {
            this.api.getStatus().subscribe((status) => this.library.set(status));
            if (job.status === 'Completed') {
              this.loadQualityIssues(1);
            }
          }
        },
        error: () => this.qualityError.set('Could not read photo quality check progress.'),
      });
  }

  private watchPeopleAnalysis(id: string): void {
    interval(1500)
      .pipe(
        startWith(0),
        switchMap(() => this.api.getPeopleAnalysis(id)),
        takeWhile(
          (job) => job.status === 'Queued' || job.status === 'Running',
          true,
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe({
        next: (job) => {
          this.peopleAnalysis.set(job);
          if (job.status !== 'Queued' && job.status !== 'Running') {
            this.api.getStatus().subscribe((status) => this.library.set(status));
            if (job.status === 'Completed') {
              this.loadPeopleFaces(1);
              this.loadPeople();
            }
          }
        },
        error: () => this.peopleError.set('Could not read people analysis progress.'),
      });
  }

  private updatePhotoDeletionMark(id: string, marked: boolean): void {
    this.updatingPhotoId.set(id);
    this.collectionActionError.set(null);
    const request = marked
      ? this.api.markForDeletion(id)
      : this.api.restorePhoto(id);
    request
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: () => {
          this.updatingPhotoId.set(null);
          this.loadPage(this.currentPage());
          this.loadDuplicateSuggestions();
          this.loadQualityIssues();
        },
        error: () => {
          this.updatingPhotoId.set(null);
          this.collectionActionError.set(
            marked
              ? 'Could not mark this file for deletion.'
              : 'Could not restore this file.',
          );
        },
      });
  }
}
