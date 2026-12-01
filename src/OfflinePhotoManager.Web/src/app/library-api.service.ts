import { HttpClient, HttpParams } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable } from 'rxjs';

export interface LibraryStatus {
  isConfigured: boolean;
  folderName: string | null;
  mediaCount: number;
  rootPath: string | null;
  dataDirectory: string;
  latestScan: ScanJob | null;
  latestDuplicateAnalysis: DuplicateAnalysisJob | null;
  latestQualityAnalysis: QualityAnalysisJob | null;
  latestPeopleAnalysis: PeopleAnalysisJob | null;
}

export interface DirectoryEntry {
  name: string;
  path: string;
}

export interface DirectoryListing {
  path: string;
  parentPath: string | null;
  directories: DirectoryEntry[];
}

export interface ScanJob {
  id: string;
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  completedUtc: string | null;
  discoveredCount: number;
  processedCount: number;
  skippedCount: number;
  failedCount: number;
  forceFullVerification: boolean;
  errorMessage: string | null;
}

export interface Photo {
  id: string;
  fileName: string;
  relativePath: string;
  mediaType: 'image' | 'video';
  fileSize: number;
  dateTakenUtc: string | null;
  lastModifiedUtc: string;
  width: number | null;
  height: number | null;
  thumbnailUrl: string | null;
  originalUrl: string | null;
  processingError: string | null;
}

export interface PhotoPage {
  items: Photo[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface ReorganizationPhoto extends Photo {
  destinationFolder: string | null;
}

export interface ReorganizationPhotoPage {
  items: ReorganizationPhoto[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface ReorganizationCopyJob {
  id: string;
  status: string;
  targetRoot: string;
  createdUtc: string;
  startedUtc: string | null;
  completedUtc: string | null;
  totalCount: number;
  processedCount: number;
  copiedCount: number;
  failedCount: number;
  errorMessage: string | null;
}

export interface ReorganizationPlan {
  id: string | null;
  targetRoot: string | null;
  folderPaths: string[];
  assignedCount: number;
  totalCount: number;
  latestCopyJob: ReorganizationCopyJob | null;
}

export interface ReorganizationCopyError {
  sourceRelativePath: string;
  destinationRelativePath: string;
  errorMessage: string;
}

export interface ReorganizationCopyErrorPage {
  items: ReorganizationCopyError[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface PhotoDateFilter {
  date?: string;
  fromDate?: string;
  toDate?: string;
  personId?: string;
  mediaType?: 'image' | 'video';
}

export interface PeopleAnalysisJob {
  id: string;
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  completedUtc: string | null;
  discoveredCount: number;
  processedCount: number;
  foundCount: number;
  failedCount: number;
  errorMessage: string | null;
}

export interface Person {
  id: string;
  name: string;
  photoCount: number;
}

export interface PeopleFace {
  id: string;
  x: number;
  y: number;
  width: number;
  height: number;
  similarity: number | null;
  photo: {
    id: string;
    fileName: string;
    relativePath: string;
    fileSize: number;
    width: number | null;
    height: number | null;
    thumbnailUrl: string;
    originalUrl: string;
  };
}

export interface PeopleFacePage {
  items: PeopleFace[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface SimilarFaces {
  minimumSimilarity: number;
  items: PeopleFace[];
}

export interface DuplicateAnalysisJob {
  id: string;
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  completedUtc: string | null;
  discoveredCount: number;
  processedCount: number;
  failedCount: number;
  errorMessage: string | null;
  maximumVisualDistance: number;
}

export interface DuplicatePhoto {
  id: string;
  fileName: string;
  relativePath: string;
  fileSize: number;
  width: number | null;
  height: number | null;
  thumbnailUrl: string;
  originalUrl: string;
}

export interface DuplicateSuggestion {
  id: string;
  matchType: 'Exact' | 'Visual';
  hammingDistance: number | null;
  reviewDecision: 'Duplicate' | 'NotDuplicate' | null;
  first: DuplicatePhoto;
  second: DuplicatePhoto;
}

export interface DuplicateSuggestionPage {
  items: DuplicateSuggestion[];
  page: number;
  pageSize: number;
  totalCount: number;
}

export interface QualityAnalysisJob {
  id: string;
  status: string;
  createdUtc: string;
  startedUtc: string | null;
  completedUtc: string | null;
  discoveredCount: number;
  processedCount: number;
  foundCount: number;
  failedCount: number;
  errorMessage: string | null;
}

export interface QualityPhoto {
  id: string;
  fileName: string;
  relativePath: string;
  fileSize: number;
  width: number | null;
  height: number | null;
  thumbnailUrl: string;
  originalUrl: string;
}

export interface QualityIssue {
  id: string;
  issueType: 'VeryBlurry' | 'NearlyWhite' | 'NearlyBlack';
  metricValue: number;
  photo: QualityPhoto;
}

export interface QualityIssuePage {
  items: QualityIssue[];
  page: number;
  pageSize: number;
  totalCount: number;
}

@Injectable({ providedIn: 'root' })
export class LibraryApi {
  private readonly http = inject(HttpClient);

  getStatus(): Observable<LibraryStatus> {
    return this.http.get<LibraryStatus>('/api/library');
  }

  browseDirectories(path: string): Observable<DirectoryListing> {
    const params = new HttpParams().set('path', path);
    return this.http.get<DirectoryListing>('/api/library/directories', { params });
  }

  selectLibrary(rootPath: string): Observable<LibraryStatus> {
    return this.http.post<LibraryStatus>('/api/library/selection', { rootPath });
  }

  getPhotos(
    page: number,
    pageSize: number,
    dateFilter: PhotoDateFilter = {},
  ): Observable<PhotoPage> {
    const params = this.photoPageParams(page, pageSize, dateFilter);
    return this.http.get<PhotoPage>('/api/photos', { params });
  }

  getMarkedForDeletionPhotos(
    page: number,
    pageSize: number,
    dateFilter: PhotoDateFilter = {},
  ): Observable<PhotoPage> {
    const params = this.photoPageParams(page, pageSize, dateFilter);
    return this.http.get<PhotoPage>('/api/photos/marked-for-deletion', { params });
  }

  markForDeletion(id: string): Observable<void> {
    return this.http.post<void>(`/api/photos/${id}/mark-for-deletion`, {});
  }

  restorePhoto(id: string): Observable<void> {
    return this.http.post<void>(`/api/photos/${id}/restore`, {});
  }

  startScan(fullVerification = false): Observable<ScanJob> {
    const params = new HttpParams().set('fullVerification', fullVerification);
    return this.http.post<ScanJob>('/api/library/scans', {}, { params });
  }

  getScan(id: string): Observable<ScanJob> {
    return this.http.get<ScanJob>(`/api/library/scans/${id}`);
  }

  cancelScan(id: string): Observable<ScanJob> {
    return this.http.post<ScanJob>(`/api/library/scans/${id}/cancel`, {});
  }

  startDuplicateAnalysis(): Observable<DuplicateAnalysisJob> {
    return this.http.post<DuplicateAnalysisJob>('/api/library/duplicates', {});
  }

  getDuplicateAnalysis(id: string): Observable<DuplicateAnalysisJob> {
    return this.http.get<DuplicateAnalysisJob>(`/api/library/duplicates/${id}`);
  }

  cancelDuplicateAnalysis(id: string): Observable<DuplicateAnalysisJob> {
    return this.http.post<DuplicateAnalysisJob>(
      `/api/library/duplicates/${id}/cancel`,
      {},
    );
  }

  getDuplicateSuggestions(
    id: string,
    page: number,
    pageSize: number,
  ): Observable<DuplicateSuggestionPage> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<DuplicateSuggestionPage>(
      `/api/library/duplicates/${id}/suggestions`,
      { params },
    );
  }

  reviewDuplicateSuggestion(
    id: string,
    decision: 'Duplicate' | 'NotDuplicate',
  ): Observable<{
    id: string;
    decision: 'Duplicate' | 'NotDuplicate';
    reviewedUtc: string;
  }> {
    return this.http.post<{
      id: string;
      decision: 'Duplicate' | 'NotDuplicate';
      reviewedUtc: string;
    }>(
      `/api/library/duplicates/suggestions/${id}/review`,
      { decision },
    );
  }

  startQualityAnalysis(): Observable<QualityAnalysisJob> {
    return this.http.post<QualityAnalysisJob>('/api/library/quality', {});
  }

  getQualityAnalysis(id: string): Observable<QualityAnalysisJob> {
    return this.http.get<QualityAnalysisJob>(`/api/library/quality/${id}`);
  }

  cancelQualityAnalysis(id: string): Observable<QualityAnalysisJob> {
    return this.http.post<QualityAnalysisJob>(
      `/api/library/quality/${id}/cancel`,
      {},
    );
  }

  getQualityIssues(
    id: string,
    page: number,
    pageSize: number,
  ): Observable<QualityIssuePage> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<QualityIssuePage>(
      `/api/library/quality/${id}/issues`,
      { params },
    );
  }

  startPeopleAnalysis(consentGiven: boolean): Observable<PeopleAnalysisJob> {
    return this.http.post<PeopleAnalysisJob>(
      '/api/library/people-analysis',
      { consentGiven },
    );
  }

  getPeopleAnalysis(id: string): Observable<PeopleAnalysisJob> {
    return this.http.get<PeopleAnalysisJob>(`/api/library/people-analysis/${id}`);
  }

  cancelPeopleAnalysis(id: string): Observable<PeopleAnalysisJob> {
    return this.http.post<PeopleAnalysisJob>(
      `/api/library/people-analysis/${id}/cancel`,
      {},
    );
  }

  getDetectedFaces(
    id: string,
    page: number,
    pageSize: number,
  ): Observable<PeopleFacePage> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<PeopleFacePage>(
      `/api/library/people-analysis/${id}/faces`,
      { params },
    );
  }

  getLatestDetectedFaces(page: number, pageSize: number): Observable<PeopleFacePage> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<PeopleFacePage>('/api/library/people/faces', { params });
  }

  getPeople(): Observable<Person[]> {
    return this.http.get<Person[]>('/api/library/people');
  }

  createPerson(name: string): Observable<Person> {
    return this.http.post<Person>('/api/library/people', { name });
  }

  getReorganizationPlan(): Observable<ReorganizationPlan> {
    return this.http.get<ReorganizationPlan>('/api/library/reorganization/plan');
  }

  saveReorganizationPlan(
    targetRoot: string,
    folderPaths: string[],
  ): Observable<Pick<ReorganizationPlan, 'id' | 'targetRoot' | 'folderPaths'>> {
    return this.http.put<Pick<ReorganizationPlan, 'id' | 'targetRoot' | 'folderPaths'>>(
      '/api/library/reorganization/plan',
      { targetRoot, folderPaths },
    );
  }

  getReorganizationPhotos(
    page: number,
    pageSize: number,
    unassignedOnly: boolean,
    mediaFilter: PhotoDateFilter = {},
  ): Observable<ReorganizationPhotoPage> {
    let params = this.photoPageParams(page, pageSize, mediaFilter);
    if (unassignedOnly) params = params.set('filter', 'unassigned');
    return this.http.get<ReorganizationPhotoPage>(
      '/api/library/reorganization/photos',
      { params },
    );
  }

  saveReorganizationAssignments(
    mediaItemIds: string[],
    folderPath: string | null,
  ): Observable<void> {
    return this.http.put<void>(
      '/api/library/reorganization/assignments',
      { mediaItemIds, folderPath },
    );
  }

  startReorganizationCopy(): Observable<ReorganizationCopyJob> {
    return this.http.post<ReorganizationCopyJob>(
      '/api/library/reorganization/copy',
      { confirmed: true },
    );
  }

  getReorganizationCopyJob(id: string): Observable<ReorganizationCopyJob> {
    return this.http.get<ReorganizationCopyJob>(
      `/api/library/reorganization/copy/${id}`,
    );
  }

  getReorganizationCopyErrors(
    id: string,
    page: number,
    pageSize: number,
  ): Observable<ReorganizationCopyErrorPage> {
    const params = new HttpParams().set('page', page).set('pageSize', pageSize);
    return this.http.get<ReorganizationCopyErrorPage>(
      `/api/library/reorganization/copy/${id}/errors`,
      { params },
    );
  }

  cancelReorganizationCopy(id: string): Observable<ReorganizationCopyJob> {
    return this.http.post<ReorganizationCopyJob>(
      `/api/library/reorganization/copy/${id}/cancel`,
      {},
    );
  }

  resumeReorganizationCopy(id: string): Observable<ReorganizationCopyJob> {
    return this.http.post<ReorganizationCopyJob>(
      `/api/library/reorganization/copy/${id}/resume`,
      {},
    );
  }

  findSimilarFaces(
    faceId: string,
    personId: string | null,
  ): Observable<SimilarFaces> {
    return this.http.post<SimilarFaces>(
      `/api/library/people/faces/${faceId}/similar`,
      { personId },
    );
  }

  assignFaceToPerson(faceId: string, personId: string): Observable<void> {
    return this.http.post<void>(
      `/api/library/people/faces/${faceId}/assign`,
      { personId },
    );
  }

  deletePerson(personId: string): Observable<void> {
    return this.http.delete<void>(`/api/library/people/${personId}`);
  }

  clearPeopleData(confirmed: boolean): Observable<void> {
    return this.http.delete<void>('/api/library/people-data', {
      body: { confirmed },
    });
  }

  exportPeopleToXmp(photoId: string, confirmed: boolean): Observable<{
    relativeSidecarPath: string;
    personNames: string[];
  }> {
    return this.http.post<{
      relativeSidecarPath: string;
      personNames: string[];
    }>(`/api/photos/${photoId}/people/export-xmp`, { confirmed });
  }

  private photoPageParams(
    page: number,
    pageSize: number,
    dateFilter: PhotoDateFilter,
  ): HttpParams {
    let params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    if (dateFilter.date) params = params.set('date', dateFilter.date);
    if (dateFilter.fromDate) params = params.set('fromDate', dateFilter.fromDate);
    if (dateFilter.toDate) params = params.set('toDate', dateFilter.toDate);
    if (dateFilter.personId) params = params.set('personId', dateFilter.personId);
    if (dateFilter.mediaType) params = params.set('mediaType', dateFilter.mediaType);
    return params;
  }
}
