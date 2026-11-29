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
  failedCount: number;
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
  processingError: string | null;
}

export interface PhotoPage {
  items: Photo[];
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

  getPhotos(page: number, pageSize: number): Observable<PhotoPage> {
    const params = new HttpParams()
      .set('page', page)
      .set('pageSize', pageSize);
    return this.http.get<PhotoPage>('/api/photos', { params });
  }

  startScan(): Observable<ScanJob> {
    return this.http.post<ScanJob>('/api/library/scans', {});
  }

  getScan(id: string): Observable<ScanJob> {
    return this.http.get<ScanJob>(`/api/library/scans/${id}`);
  }

  cancelScan(id: string): Observable<ScanJob> {
    return this.http.post<ScanJob>(`/api/library/scans/${id}/cancel`, {});
  }
}
