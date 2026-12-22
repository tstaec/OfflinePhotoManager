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
    localStorage.removeItem('autoWriteXmp');
    await TestBed.configureTestingModule({
      imports: [App],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.match('/api/library/people').forEach((request) => request.flush([]));
    httpTesting
      .match((request) => request.url === '/api/library/people/faces')
      .forEach((request) =>
        request.flush({ items: [], page: 1, pageSize: 30, totalCount: 0 }),
      );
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

  it('keeps photo browsing as the home page and groups checks behind its menu', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [catalogPhoto('photo-1', 'holiday.jpg')],
      page: 1,
      pageSize: 60,
      totalCount: 1,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    httpTesting.expectOne('/api/library/people/faces?page=1&pageSize=30').flush({
      items: [],
      page: 1,
      pageSize: 30,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library/people').flush([]);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.querySelector('#page-title')?.textContent).toContain('Browse photos');
    expect(page.textContent).toContain('holiday.jpg');
    expect(page.querySelector('[aria-label="Check photo quality"]')).toBeNull();
    expect(page.querySelector('[aria-label="Find duplicates"]')).toBeNull();

    (page.querySelector('[aria-label="Open checks and tools"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(page.querySelector('#page-title')?.textContent).toContain('Checks & tools');
    expect(page.querySelector('.media-card')).toBeNull();
    expect(page.querySelector('[aria-label="Check photo quality"]')).not.toBeNull();
    expect(page.querySelector('[aria-label="Find duplicates"]')).not.toBeNull();
    expect(page.querySelector('[aria-label="Find people"]')).not.toBeNull();
    expect(page.querySelector('[aria-label="Reorganize library"]')).not.toBeNull();

    (page.querySelector('[aria-label="Browse photos"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(page.querySelector('#page-title')?.textContent).toContain('Browse photos');
    expect(page.querySelector('.media-card')).not.toBeNull();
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
          originalUrl: '/api/photos/photo-1/original',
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
    const originalLink = page.querySelector('.media-card__path') as HTMLAnchorElement;
    expect(originalLink.getAttribute('href')).toBe('/api/photos/photo-1/original');
    expect(originalLink.target).toBe('_blank');

    (page.querySelector('.media-card__zoom') as HTMLButtonElement).click();
    fixture.detectChanges();
    const lightbox = page.querySelector('[aria-labelledby="lightbox-title"]');
    expect(lightbox?.textContent).toContain('holiday.jpg');
    expect(lightbox?.querySelector('img')?.getAttribute('src')).toBe(
      '/api/photos/photo-1/original',
    );
    expect(lightbox?.querySelector('a')?.getAttribute('href')).toBe(
      '/api/photos/photo-1/original',
    );
  });

  it('marks files for deletion without deleting them and allows restoring them', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [catalogPhoto('photo-1', 'holiday.jpg')],
      page: 1,
      pageSize: 60,
      totalCount: 1,
    });
    httpTesting.expectOne('/api/library').flush({
      ...readyLibrary(),
      latestScan: {
        id: 'scan-1',
        status: 'Completed',
        createdUtc: '2025-01-02T00:00:00Z',
        startedUtc: '2025-01-02T00:00:01Z',
        completedUtc: '2025-01-02T00:00:02Z',
        discoveredCount: 1,
        processedCount: 1,
        skippedCount: 0,
        failedCount: 0,
        forceFullVerification: false,
        errorMessage: null,
      },
    });
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const markButton = page.querySelector(
      '.media-card button[aria-label="Mark for deletion: holiday.jpg"]',
    ) as HTMLButtonElement;
    expect(markButton.querySelector('svg')).not.toBeNull();
    markButton.click();
    const mark = httpTesting.expectOne('/api/photos/photo-1/mark-for-deletion');
    expect(mark.request.method).toBe('POST');
    mark.flush(null);
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    fixture.detectChanges();
    expect(page.textContent).toContain('No photos to display');

    (page.querySelector('.page-heading-actions button') as HTMLButtonElement).click();
    httpTesting
      .expectOne('/api/photos/marked-for-deletion?page=1&pageSize=60')
      .flush({
        items: [catalogPhoto('photo-1', 'holiday.jpg')],
        page: 1,
        pageSize: 60,
        totalCount: 1,
      });
    fixture.detectChanges();
    expect(page.textContent).toContain('Only ignored in the app');
    (page.querySelector('.media-card .secondary-button') as HTMLButtonElement).click();
    const restore = httpTesting.expectOne('/api/photos/photo-1/restore');
    expect(restore.request.method).toBe('POST');
    restore.flush(null);
    httpTesting
      .expectOne('/api/photos/marked-for-deletion?page=1&pageSize=60')
      .flush({
        items: [],
        page: 1,
        pageSize: 60,
        totalCount: 0,
      });
    fixture.detectChanges();

    (page.querySelector('.page-heading-actions button') as HTMLButtonElement).click();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [catalogPhoto('photo-1', 'holiday.jpg')],
      page: 1,
      pageSize: 60,
      totalCount: 1,
    });
    fixture.detectChanges();
    expect(page.textContent).toContain('holiday.jpg');
    expect(page.querySelector(
      '.media-card button[aria-label="Mark for deletion: holiday.jpg"] svg',
    )).not.toBeNull();
  });

  it('filters the media list by an exact date or an inclusive date range', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const form = page.querySelector(
      'form[aria-label="Filter media by date and person"]',
    ) as HTMLFormElement;
    const inputs = form.querySelectorAll('input[type="date"]');
    (inputs[0] as HTMLInputElement).value = '2025-05-10';
    inputs[0].dispatchEvent(new Event('input'));
    fixture.detectChanges();
    (form.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    const exactDateRequest = httpTesting.expectOne(
      (request) =>
        request.url === '/api/photos' &&
        request.params.get('date') === '2025-05-10',
    );
    expect(exactDateRequest.request.params.get('fromDate')).toBeNull();
    expect(exactDateRequest.request.params.get('toDate')).toBeNull();
    exactDateRequest.flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });

    (inputs[0] as HTMLInputElement).value = '';
    inputs[0].dispatchEvent(new Event('input'));
    (inputs[1] as HTMLInputElement).value = '2025-05-10';
    inputs[1].dispatchEvent(new Event('input'));
    (inputs[2] as HTMLInputElement).value = '2025-05-12';
    inputs[2].dispatchEvent(new Event('input'));
    fixture.detectChanges();
    (form.querySelector('button[type="submit"]') as HTMLButtonElement).click();
    const rangeRequest = httpTesting.expectOne(
      (request) =>
        request.url === '/api/photos' &&
        request.params.get('fromDate') === '2025-05-10' &&
        request.params.get('toDate') === '2025-05-12',
    );
    expect(rangeRequest.request.params.get('date')).toBeNull();
    rangeRequest.flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });

    (form.querySelector('button[type="button"]') as HTMLButtonElement).click();
    const clearedRequest = httpTesting.expectOne('/api/photos?page=1&pageSize=60');
    expect(clearedRequest.request.params.get('date')).toBeNull();
    expect(clearedRequest.request.params.get('fromDate')).toBeNull();
    expect(clearedRequest.request.params.get('toDate')).toBeNull();
    clearedRequest.flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
  });

  it('supports optional full verification for a confirmed library scan', () => {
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

    const verification = fixture.nativeElement.querySelector(
      '[aria-labelledby="scan-confirm-title"] input[type="checkbox"]',
    ) as HTMLInputElement;
    expect(verification.checked).toBe(false);
    verification.checked = true;
    verification.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (fixture.nativeElement.querySelector(
      '[aria-labelledby="scan-confirm-title"] .primary-button',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();

    const start = httpTesting.expectOne(
      (request) =>
        request.url === '/api/library/scans' &&
        request.params.get('fullVerification') === 'true',
    );
    expect(start.request.method).toBe('POST');
    start.flush({
      id: 'scan-1',
      status: 'Queued',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: null,
      completedUtc: null,
      discoveredCount: 0,
      processedCount: 0,
      skippedCount: 0,
      failedCount: 0,
      forceFullVerification: true,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library/scans/scan-1').flush({
      id: 'scan-1',
      status: 'Completed',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: '2025-01-02T00:00:01Z',
      completedUtc: '2025-01-02T00:00:02Z',
      discoveredCount: 1,
      processedCount: 1,
      skippedCount: 0,
      failedCount: 0,
      forceFullVerification: true,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('full verification');
  });

  it('requires confirmation and supports reviewing duplicate suggestions', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    fixture.detectChanges();

    (fixture.nativeElement.querySelector(
      '[aria-label="Open checks and tools"]',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector(
      '[aria-label="Find duplicates"]',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('a match can be reported');
    expect(fixture.nativeElement.textContent).toContain('4 bits or less out of 63');
    httpTesting.expectNone(
      (request) => request.method === 'POST' && request.url === '/api/library/duplicates',
    );

    const consent = fixture.nativeElement.querySelector(
      '.duplicate-consent input',
    ) as HTMLInputElement;
    consent.checked = true;
    consent.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (fixture.nativeElement.querySelector(
      '[aria-labelledby="duplicate-confirm-title"] .primary-button',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();

    const start = httpTesting.expectOne('/api/library/duplicates');
    expect(start.request.method).toBe('POST');
    start.flush({
      id: 'analysis-1',
      status: 'Queued',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: null,
      completedUtc: null,
      discoveredCount: 0,
      processedCount: 0,
      skippedCount: 0,
      failedCount: 0,
      forceFullVerification: false,
      errorMessage: null,
      maximumVisualDistance: 4,
    });

    httpTesting.expectOne('/api/library/duplicates/analysis-1').flush({
      id: 'analysis-1',
      status: 'Completed',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: '2025-01-02T00:00:01Z',
      completedUtc: '2025-01-02T00:00:02Z',
      discoveredCount: 2,
      processedCount: 2,
      skippedCount: 0,
      failedCount: 0,
      forceFullVerification: false,
      errorMessage: null,
      maximumVisualDistance: 4,
    });
    httpTesting.expectOne('/api/library').flush({
      ...readyLibrary(),
      latestDuplicateAnalysis: null,
    });
    httpTesting
      .expectOne('/api/library/duplicates/analysis-1/suggestions?page=1&pageSize=30')
      .flush({
        items: [
          {
            id: 'suggestion-1',
            matchType: 'Visual',
            hammingDistance: 2,
            reviewDecision: null,
            first: duplicatePhoto('photo-1', 'first.jpg'),
            second: duplicatePhoto('photo-2', 'second.jpg'),
          },
        ],
        page: 1,
        pageSize: 30,
        totalCount: 1,
      });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Visual match · 2/63 hash distance (≤ 4)',
    );
    const duplicateSection = fixture.nativeElement.querySelector(
      'details.duplicate-review',
    ) as HTMLDetailsElement;
    expect(duplicateSection.open).toBe(false);
    expect(duplicateSection.querySelector('summary')?.textContent)
      .toContain('Suggested duplicate pairs');
    expect(duplicateSection.querySelector('article.duplicate-pair')?.textContent)
      .toContain('first.jpg');
    (fixture.nativeElement.querySelector(
      '.duplicate-review-actions .primary-button',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();
    const review = httpTesting.expectOne(
      '/api/library/duplicates/suggestions/suggestion-1/review',
    );
    expect(review.request.body).toEqual({ decision: 'Duplicate' });
    review.flush({
      id: 'suggestion-1',
      decision: 'Duplicate',
      reviewedUtc: '2025-01-02T00:00:03Z',
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Marked as duplicate');
  });

  it('requires confirmation and displays local photo quality findings', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    fixture.detectChanges();

    (fixture.nativeElement.querySelector(
      '[aria-label="Open checks and tools"]',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector(
      '[aria-label="Check photo quality"]',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain(
      'Check for blurry or blank photos?',
    );
    httpTesting.expectNone(
      (request) => request.method === 'POST' && request.url === '/api/library/quality',
    );

    const consent = fixture.nativeElement.querySelector(
      '[aria-labelledby="quality-confirm-title"] input[type="checkbox"]',
    ) as HTMLInputElement;
    consent.checked = true;
    consent.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (fixture.nativeElement.querySelector(
      '[aria-labelledby="quality-confirm-title"] .primary-button',
    ) as HTMLButtonElement).click();
    fixture.detectChanges();

    const start = httpTesting.expectOne('/api/library/quality');
    expect(start.request.method).toBe('POST');
    start.flush({
      id: 'quality-1',
      status: 'Queued',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: null,
      completedUtc: null,
      discoveredCount: 0,
      processedCount: 0,
      foundCount: 0,
      failedCount: 0,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library/quality/quality-1').flush({
      id: 'quality-1',
      status: 'Completed',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: '2025-01-02T00:00:01Z',
      completedUtc: '2025-01-02T00:00:02Z',
      discoveredCount: 1,
      processedCount: 1,
      foundCount: 1,
      failedCount: 0,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    httpTesting.expectOne(
      '/api/library/quality/quality-1/issues?page=1&pageSize=30',
    ).flush({
      items: [
        {
          id: 'issue-1',
          issueType: 'VeryBlurry',
          metricValue: 1.5,
          photo: {
            id: 'photo-1',
            fileName: 'soft.jpg',
            relativePath: 'soft.jpg',
            fileSize: 2048,
            width: 120,
            height: 80,
            thumbnailUrl: '/api/photos/photo-1/thumbnail',
            originalUrl: '/api/photos/photo-1/original',
          },
        },
      ],
      page: 1,
      pageSize: 30,
      totalCount: 1,
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain(
      'Very blurry · sharpness score 1.50',
    );
    expect(
      (fixture.nativeElement.querySelector('.duplicate-photo-details a') as HTMLAnchorElement)
        .getAttribute('href'),
    ).toBe('/api/photos/photo-1/original');
    const qualitySection = fixture.nativeElement.querySelector(
      'details.duplicate-review[aria-labelledby="quality-review-title"]',
    ) as HTMLDetailsElement;
    expect(qualitySection.open).toBe(false);
    expect(qualitySection.querySelector('summary')?.textContent)
      .toContain('Photo quality suggestions');
    expect(qualitySection.querySelector('article.duplicate-pair')?.textContent)
      .toContain('soft.jpg');
  });

  it('requires explicit consent, supports manual person tagging, filtering, and XMP export', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    httpTesting.expectOne('/api/library/people/faces?page=1&pageSize=30').flush({
      items: [],
      page: 1,
      pageSize: 30,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library/people').flush([]);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    (page.querySelector('[aria-label="Open checks and tools"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const findPeopleButton = page.querySelector<HTMLButtonElement>(
      'button[aria-label="Find people"]',
    );
    expect(findPeopleButton).toBeDefined();
    findPeopleButton!.click();
    fixture.detectChanges();
    expect(page.textContent).toContain('Find faces in this photo library?');
    httpTesting.expectNone(
      (request) => request.method === 'POST' && request.url === '/api/library/people-analysis',
    );

    const consent = page.querySelector(
      '[aria-labelledby="people-confirm-title"] input[type="checkbox"]',
    ) as HTMLInputElement;
    consent.checked = true;
    consent.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (page.querySelector(
      '[aria-labelledby="people-confirm-title"] .primary-button',
    ) as HTMLButtonElement).click();

    const start = httpTesting.expectOne('/api/library/people-analysis');
    expect(start.request.body).toEqual({ consentGiven: true });
    start.flush({
      id: 'people-1',
      status: 'Queued',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: null,
      completedUtc: null,
      discoveredCount: 1,
      processedCount: 0,
      foundCount: 0,
      failedCount: 0,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library/people-analysis/people-1').flush({
      id: 'people-1',
      status: 'Completed',
      createdUtc: '2025-01-02T00:00:00Z',
      startedUtc: '2025-01-02T00:00:01Z',
      completedUtc: '2025-01-02T00:00:02Z',
      discoveredCount: 1,
      processedCount: 1,
      foundCount: 1,
      failedCount: 0,
      errorMessage: null,
    });
    httpTesting.expectOne('/api/library').flush({
      ...readyLibrary(),
      latestPeopleAnalysis: {
        id: 'people-1',
        status: 'Completed',
        createdUtc: '2025-01-02T00:00:00Z',
        startedUtc: '2025-01-02T00:00:01Z',
        completedUtc: '2025-01-02T00:00:02Z',
        discoveredCount: 1,
        processedCount: 1,
        foundCount: 1,
        failedCount: 0,
        errorMessage: null,
      },
    });
    httpTesting.expectOne('/api/library/people/faces?page=1&pageSize=30').flush({
      items: [
        {
          id: 'face-1',
          x: 0.2,
          y: 0.1,
          width: 0.3,
          height: 0.4,
          similarity: null,
          photo: {
            id: 'photo-1',
            fileName: 'portrait.jpg',
            relativePath: 'portrait.jpg',
            fileSize: 2048,
            width: 120,
            height: 80,
            thumbnailUrl: '/api/photos/photo-1/thumbnail',
            originalUrl: '/api/photos/photo-1/original',
          },
        },
      ],
      page: 1,
      pageSize: 30,
      totalCount: 1,
    });
    httpTesting.expectOne('/api/library/people').flush([]);
    fixture.detectChanges();
    expect(page.textContent).toContain('portrait.jpg');

    const nameInput = page.querySelector(
      'form[aria-label="Create a person"] input',
    ) as HTMLInputElement;
    nameInput.value = 'Alice';
    nameInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    (page.querySelector(
      'form[aria-label="Create a person"] button[type="submit"]',
    ) as HTMLButtonElement).click();
    const createPerson = httpTesting.expectOne('/api/library/people');
    expect(createPerson.request.body).toEqual({ name: 'Alice' });
    createPerson.flush({ id: 'person-1', name: 'Alice', photoCount: 0 });
    fixture.detectChanges();

    const autoXmp = page.querySelector(
      'details[aria-labelledby="people-review-title"] input[type="checkbox"]',
    ) as HTMLInputElement;
    expect(autoXmp.checked).toBe(false);
    autoXmp.checked = true;
    autoXmp.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const assignButton = Array.from(page.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Assign face');
    assignButton!.click();
    const assignFace = httpTesting.expectOne('/api/library/people/faces/face-1/assign');
    expect(assignFace.request.body).toEqual({ personId: 'person-1' });
    assignFace.flush(null);
    const exportRequest = httpTesting.expectOne(
      '/api/photos/photo-1/people/export-xmp',
    );
    expect(exportRequest.request.body).toEqual({ confirmed: true });
    exportRequest.flush({
      relativeSidecarPath: 'portrait.xmp',
      personNames: ['Alice'],
    });
    httpTesting.expectOne('/api/library/people').flush([
      { id: 'person-1', name: 'Alice', photoCount: 1 },
    ]);
    fixture.detectChanges();
    expect(page.textContent).toContain('Wrote Alice to portrait.xmp.');

    (page.querySelector('[aria-label="Browse photos"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const personFilter = page.querySelector(
      'form[aria-label="Filter media by date and person"] select',
    ) as HTMLSelectElement;
    personFilter.value = 'person-1';
    personFilter.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (page.querySelector(
      'form[aria-label="Filter media by date and person"] button[type="submit"]',
    ) as HTMLButtonElement).click();
    const filteredPhotos = httpTesting.expectOne(
      (request) =>
        request.url === '/api/photos' &&
        request.params.get('personId') === 'person-1',
    );
    filteredPhotos.flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });

    fixture.detectChanges();
  });

  it('removes a similar face after it is successfully assigned to a person', () => {
    const fixture = TestBed.createComponent(App);
    fixture.detectChanges();
    httpTesting.expectOne('/api/photos?page=1&pageSize=60').flush({
      items: [],
      page: 1,
      pageSize: 60,
      totalCount: 0,
    });
    httpTesting.expectOne('/api/library').flush(readyLibrary());
    httpTesting.expectOne('/api/library/people/faces?page=1&pageSize=30').flush({
      items: [
        {
          id: 'seed-face',
          x: 0.1,
          y: 0.1,
          width: 0.3,
          height: 0.3,
          similarity: null,
          photo: {
            id: 'seed-photo',
            fileName: 'seed.jpg',
            relativePath: 'seed.jpg',
            fileSize: 2048,
            width: 120,
            height: 80,
            thumbnailUrl: '/api/photos/seed-photo/thumbnail',
            originalUrl: '/api/photos/seed-photo/original',
          },
        },
      ],
      page: 1,
      pageSize: 30,
      totalCount: 1,
    });
    httpTesting.expectOne('/api/library/people').flush([
      { id: 'person-1', name: 'Alice', photoCount: 0 },
    ]);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    (page.querySelector('[aria-label="Open checks and tools"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const peopleSection = page.querySelector(
      'details[aria-labelledby="people-review-title"]',
    ) as HTMLElement;
    const personSelect = peopleSection.querySelector('select') as HTMLSelectElement;
    personSelect.value = 'person-1';
    personSelect.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const findSimilarButton = Array.from(peopleSection.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Find similar');
    findSimilarButton!.click();
    const similarRequest = httpTesting.expectOne(
      '/api/library/people/faces/seed-face/similar',
    );
    expect(similarRequest.request.body).toEqual({ personId: 'person-1' });
    similarRequest.flush({
      minimumSimilarity: 0.72,
      items: [
        {
          id: 'similar-face',
          x: 0.2,
          y: 0.2,
          width: 0.25,
          height: 0.25,
          similarity: 0.9,
          photo: {
            id: 'similar-photo',
            fileName: 'similar.jpg',
            relativePath: 'similar.jpg',
            fileSize: 3072,
            width: 80,
            height: 160,
            thumbnailUrl: '/api/photos/similar-photo/thumbnail',
            originalUrl: '/api/photos/similar-photo/original',
          },
        },
      ],
    });
    fixture.detectChanges();
    expect(peopleSection.textContent).toContain('similar.jpg');

    const similarPhotoButton = peopleSection.querySelector<HTMLButtonElement>(
      '.similar-photo-preview',
    );
    expect(similarPhotoButton).not.toBeNull();
    similarPhotoButton!.click();
    fixture.detectChanges();
    const previewDialog = page.querySelector<HTMLElement>(
      '[aria-labelledby="lightbox-title"]',
    );
    expect(previewDialog?.textContent).toContain('similar.jpg');
    expect(previewDialog?.querySelector('img')?.getAttribute('src')).toBe(
      '/api/photos/similar-photo/original',
    );
    previewDialog?.querySelector<HTMLButtonElement>('button')?.click();
    fixture.detectChanges();
    expect(page.querySelector('[aria-labelledby="lightbox-title"]')).toBeNull();

    const addToPersonButton = Array.from(peopleSection.querySelectorAll('button'))
      .find((button) => button.textContent?.trim() === 'Add to selected person');
    addToPersonButton!.click();
    fixture.detectChanges();
    const assignRequest = httpTesting.expectOne(
      '/api/library/people/faces/similar-face/assign',
    );
    expect(peopleSection.textContent).toContain('similar.jpg');
    assignRequest.flush(null);
    httpTesting.expectOne('/api/library/people').flush([
      { id: 'person-1', name: 'Alice', photoCount: 1 },
    ]);
    fixture.detectChanges();

    expect(peopleSection.textContent).not.toContain('similar.jpg');
    expect(peopleSection.textContent).toContain('seed.jpg');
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
          dataDirectory: '/tmp/offline-photo-manager-data',
          latestScan: null,
          latestDuplicateAnalysis: null,
          latestQualityAnalysis: null,
          latestPeopleAnalysis: null,
        },
  );
}

function readyLibrary() {
  return {
    isConfigured: true,
    folderName: 'photo-library',
    mediaCount: 0,
    rootPath: '/tmp/photo-library',
    dataDirectory: '/tmp/offline-photo-manager-data',
    latestScan: null,
    latestDuplicateAnalysis: null,
    latestQualityAnalysis: null,
    latestPeopleAnalysis: null,
  };
}

function catalogPhoto(id: string, fileName: string) {
  return {
    id,
    fileName,
    relativePath: fileName,
    mediaType: 'image',
    fileSize: 2048,
    dateTakenUtc: null,
    lastModifiedUtc: '2025-01-02T00:00:00Z',
    width: 120,
    height: 80,
    thumbnailUrl: `/api/photos/${id}/thumbnail`,
    originalUrl: `/api/photos/${id}/original`,
    processingError: null,
  };
}

function duplicatePhoto(id: string, fileName: string) {
  return {
    id,
    fileName,
    relativePath: fileName,
    fileSize: 2048,
    width: 120,
    height: 80,
    thumbnailUrl: `/api/photos/${id}/thumbnail`,
    originalUrl: `/api/photos/${id}/original`,
  };
}
