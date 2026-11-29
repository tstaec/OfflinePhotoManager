import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { App } from './app';

describe('App', () => {
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('shows a clear setup state when no library is configured', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    flushStartupRequests(httpTesting, false);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.textContent).toContain('Choose a library folder to get started');
    expect(page.textContent).toContain('The app will not scan until you explicitly start it.');
  });

  it('lets the user select a library folder from the menu without starting a scan', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    flushStartupRequests(httpTesting, false);
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.topbar-actions .secondary-button') as HTMLButtonElement)
      .click();
    fixture.detectChanges();

    httpTesting
      .expectOne(
        (request) =>
          request.url === '/api/library/directories' &&
          request.params.get('path') === '/',
      )
      .flush({
        path: '/',
        parentPath: null,
        directories: [{ name: 'home', path: '/home' }],
      });
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.directory-item') as HTMLButtonElement).click();
    fixture.detectChanges();
    httpTesting
      .expectOne(
        (request) =>
          request.url === '/api/library/directories' &&
          request.params.get('path') === '/home',
      )
      .flush({
        path: '/home',
        parentPath: '/',
        directories: [{ name: 'Pictures', path: '/home/Pictures' }],
      });
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.directory-item') as HTMLButtonElement).click();
    fixture.detectChanges();
    httpTesting
      .expectOne(
        (request) =>
          request.url === '/api/library/directories' &&
          request.params.get('path') === '/home/Pictures',
      )
      .flush({ path: '/home/Pictures', parentPath: '/home', directories: [] });
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.dialog-actions .primary-button') as HTMLButtonElement)
      .click();
    fixture.detectChanges();
    const selection = httpTesting.expectOne('/api/library/selection');
    expect(selection.request.method).toBe('POST');
    expect(selection.request.body).toEqual({ rootPath: '/home/Pictures' });
    selection.flush({ ...readyLibrary(), rootPath: '/home/Pictures' });
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Library ready');
    httpTesting.expectNone((request) => request.method === 'POST' && request.url.includes('/scans'));
  });

  it('explains that a missing browse route requires restarting the API', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    flushStartupRequests(httpTesting, false);
    fixture.detectChanges();

    (fixture.nativeElement.querySelector('.topbar-actions .secondary-button') as HTMLButtonElement)
      .click();
    fixture.detectChanges();
    httpTesting
      .expectOne(
        (request) =>
          request.url === '/api/library/directories' &&
          request.params.get('path') === '/',
      )
      .flush({}, { status: 404, statusText: 'Not Found' });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Folder browsing is missing from the running API. Restart the .NET API, then try again.',
    );
  });

  it('renders media returned by the paginated API', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    const photoRequest = httpTesting.expectOne(
      (request) => request.url === '/api/photos',
    );
    photoRequest.flush({
      items: [
        {
          id: 'photo-1',
          fileName: 'holiday.jpg',
          relativePath: '2025/holiday.jpg',
          mediaType: 'image',
          fileSize: 2048,
          dateTakenUtc: null,
          lastModifiedUtc: '2025-01-02T00:00:00Z',
          width: 120,
          height: 80,
          thumbnailUrl: '/api/photos/photo-1/thumbnail',
          processingError: null,
        },
      ],
      page: 1,
      pageSize: 60,
      totalCount: 1,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.textContent).toContain('holiday.jpg');
    expect(page.textContent).toContain('120 × 80');
    expect(page.querySelector('img')?.getAttribute('src')).toBe(
      '/api/photos/photo-1/thumbnail',
    );
  });

  it('requires confirmation before submitting a configured library scan', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne((request) => request.url === '/api/photos').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    fixture.detectChanges();

    const scanButton = fixture.nativeElement.querySelector(
      '.page-heading .primary-button',
    ) as HTMLButtonElement;
    scanButton.click();
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('/tmp/photo-library');
    expect(fixture.nativeElement.textContent).toContain('Originals are not moved');
    httpTesting.expectNone((request) => request.method === 'POST');
  });

  it('reports an API failure instead of displaying an empty success state', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting
      .expectOne((request) => request.url === '/api/photos')
      .error(new ProgressEvent('network error'));
    httpTesting.expectOne('/api/library').error(new ProgressEvent('network error'));
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Could not load photos. Check that the local API is running.',
    );
  });
});

function flushStartupRequests(httpTesting: HttpTestingController, configured: boolean): void {
  httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
    items: [],
    page: 1,
    pageSize: 60,
    totalCount: 0,
  });
  httpTesting.expectOne('/api/library').flush(
    configured
      ? readyLibrary()
      : {
          isConfigured: false,
          folderName: null,
          mediaCount: 0,
          rootPath: null,
          dataDirectory: '/tmp/photo-manager-data',
          latestScan: null,
        },
  );
}

function readyLibrary() {
  return {
    isConfigured: true,
    folderName: 'photo-library',
    mediaCount: 0,
    rootPath: '/tmp/photo-library',
    dataDirectory: '/tmp/photo-manager-data',
    latestScan: null,
  };
}
