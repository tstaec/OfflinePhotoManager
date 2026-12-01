import { provideHttpClient } from '@angular/common/http';
import {
  HttpTestingController,
  provideHttpClientTesting,
} from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ReorganizationComponent } from './reorganization.component';

describe('ReorganizationComponent', () => {
  let httpTesting: HttpTestingController;

  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [ReorganizationComponent],
      providers: [provideHttpClient(), provideHttpClientTesting()],
    }).compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => httpTesting.verify());

  it('shows the source directory and saves a photo assignment to a target folder', () => {
    const fixture = TestBed.createComponent(ReorganizationComponent);
    fixture.detectChanges();
    flushInitialRequests(httpTesting, null);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    expect(page.textContent).toContain('2024/Trips');
    expect(page.textContent).toContain('family.jpg');
    expect(page.textContent).toContain('2025');

    const folder = Array.from(page.querySelectorAll<HTMLButtonElement>('.reorganization-folder'))
      .find((button) => button.textContent?.includes('2025'));
    folder!.click();
    const photoCheckbox = page.querySelector(
      'input[aria-label="Select family.jpg"]',
    ) as HTMLInputElement;
    photoCheckbox.checked = true;
    photoCheckbox.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const assignButton = Array.from(page.querySelectorAll<HTMLButtonElement>('button'))
      .find((button) => button.textContent?.includes('Assign 1 selected'));
    assignButton!.click();
    const assignment = httpTesting.expectOne('/api/library/reorganization/assignments');
    expect(assignment.request.body).toEqual({
      mediaItemIds: ['photo-1'],
      folderPath: 'Trips/2025',
    });
    assignment.flush(null);

    httpTesting.expectOne('/api/library/reorganization/plan').flush({
      id: 'plan-1',
      targetRoot: '/tmp/organized',
      folderPaths: ['Trips', 'Trips/2025'],
      assignedCount: 1,
      totalCount: 1,
      latestCopyJob: null,
    });
    httpTesting
      .expectOne(
        '/api/library/reorganization/photos?page=1&pageSize=60',
      )
      .flush(photoPage('Trips/2025'));
    fixture.detectChanges();

    expect(
      (page.querySelector('select[aria-label="Destination for family.jpg"]') as HTMLSelectElement)
        .value,
    ).toBe('Trips/2025');
    expect(page.textContent).toContain('1 assigned');
  });

  it('sends the media type and date filters when loading photos', () => {
    const fixture = TestBed.createComponent(ReorganizationComponent);
    fixture.detectChanges();
    flushInitialRequests(httpTesting, null);
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const type = page.querySelector(
      'form[aria-label="Filter media by date, person and type"] select',
    ) as HTMLSelectElement;
    type.value = 'video';
    type.dispatchEvent(new Event('change'));
    const from = page.querySelectorAll<HTMLInputElement>(
      'form[aria-label="Filter media by date, person and type"] input',
    )[1];
    from.value = '2024-01-01';
    from.dispatchEvent(new Event('input'));
    (page.querySelector(
      'form[aria-label="Filter media by date, person and type"]',
    ) as HTMLFormElement).dispatchEvent(new Event('submit'));

    const request = httpTesting.expectOne(
      (candidate) =>
        candidate.url === '/api/library/reorganization/photos' &&
        candidate.params.get('mediaType') === 'video' &&
        candidate.params.get('fromDate') === '2024-01-01',
    );
    request.flush(photoPage(null));
  });

  it('requires an explicit warning acknowledgement before starting the copy job', () => {
    const fixture = TestBed.createComponent(ReorganizationComponent);
    fixture.detectChanges();
    flushInitialRequests(httpTesting, 'Trips/2025');
    fixture.detectChanges();

    const page = fixture.nativeElement as HTMLElement;
    const copyButton = Array.from(page.querySelectorAll<HTMLButtonElement>('button'))
      .find((button) => button.textContent?.trim() === 'Copy to new structure');
    expect(copyButton?.disabled).toBe(false);
    copyButton!.click();
    fixture.detectChanges();

    expect(page.textContent).toContain('substantial additional disk space');
    httpTesting.expectNone('/api/library/reorganization/copy');

    const consent = page.querySelector(
      '[aria-labelledby="copy-warning-title"] input[type="checkbox"]',
    ) as HTMLInputElement;
    consent.checked = true;
    consent.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    (page.querySelector(
      '[aria-labelledby="copy-warning-title"] .primary-button',
    ) as HTMLButtonElement).click();

    const start = httpTesting.expectOne('/api/library/reorganization/copy');
    expect(start.request.body).toEqual({ confirmed: true });
    start.flush(copyJob('Queued'));
    httpTesting
      .expectOne('/api/library/reorganization/copy/copy-1')
      .flush(copyJob('Completed'));
    fixture.detectChanges();
    expect(page.textContent).toContain('Completed');
    expect(page.textContent).toContain('1 / 1 processed');
  });
});

function flushInitialRequests(
  httpTesting: HttpTestingController,
  destinationFolder: string | null,
): void {
  httpTesting.expectOne('/api/library/reorganization/plan').flush({
    id: 'plan-1',
    targetRoot: '/tmp/organized',
    folderPaths: ['Trips', 'Trips/2025'],
    assignedCount: destinationFolder ? 1 : 0,
    totalCount: 1,
    latestCopyJob: null,
  });
  httpTesting.expectOne('/api/library/people').flush([]);
  httpTesting
    .expectOne('/api/library/reorganization/photos?page=1&pageSize=60')
    .flush(photoPage(destinationFolder));
}

function photoPage(destinationFolder: string | null) {
  return {
    items: [
      {
        id: 'photo-1',
        fileName: 'family.jpg',
        relativePath: '2024/Trips/family.jpg',
        mediaType: 'image',
        fileSize: 2048,
        dateTakenUtc: '2025-01-02T00:00:00Z',
        lastModifiedUtc: '2025-01-03T00:00:00Z',
        width: 120,
        height: 80,
        thumbnailUrl: '/api/photos/photo-1/thumbnail',
        originalUrl: '/api/photos/photo-1/original',
        processingError: null,
        destinationFolder,
      },
    ],
    page: 1,
    pageSize: 60,
    totalCount: 1,
  };
}

function copyJob(status: string) {
  return {
    id: 'copy-1',
    status,
    targetRoot: '/tmp/organized',
    createdUtc: '2025-01-02T00:00:00Z',
    startedUtc: status === 'Queued' ? null : '2025-01-02T00:00:01Z',
    completedUtc: status === 'Completed' ? '2025-01-02T00:00:02Z' : null,
    totalCount: 1,
    processedCount: status === 'Completed' ? 1 : 0,
    copiedCount: status === 'Completed' ? 1 : 0,
    failedCount: 0,
    errorMessage: null,
  };
}
