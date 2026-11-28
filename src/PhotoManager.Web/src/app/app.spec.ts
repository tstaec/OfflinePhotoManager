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
    })
      .compileComponents();
    httpTesting = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    httpTesting.verify();
  });

  it('renders the greeting returned by the API', () => {
    const fixture = TestBed.createComponent(App);
    httpTesting.expectOne('/api/hello').flush({ message: 'Hello, world!' });
    fixture.detectChanges();

    const heading = fixture.nativeElement.querySelector('h1');
    expect(heading.textContent).toContain('Hello, world!');
  });

  it('shows an error when the API cannot be reached', () => {
    const fixture = TestBed.createComponent(App);
    httpTesting
      .expectOne('/api/hello')
      .error(new ProgressEvent('network error'));
    fixture.detectChanges();

    const error = fixture.nativeElement.querySelector('[role="alert"]');
    expect(error.textContent).toContain('Could not reach the API');
  });
});
