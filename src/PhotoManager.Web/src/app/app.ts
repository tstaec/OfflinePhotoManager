import { HttpClient } from '@angular/common/http';
import { Component, signal } from '@angular/core';

@Component({
  selector: 'app-root',
  styleUrl: './app.scss',
  templateUrl: './app.html',
})
export class App {
  protected readonly message = signal('Connecting to the API…');
  protected readonly connectionError = signal<string | null>(null);

  constructor(http: HttpClient) {
    http.get<HelloResponse>('/api/hello').subscribe({
      next: (response) => this.message.set(response.message),
      error: () => {
        this.message.set('Photo Manager');
        this.connectionError.set(
          'Could not reach the API. Start the .NET service and refresh this page.',
        );
      },
    });
  }
}

interface HelloResponse {
  message: string;
}
