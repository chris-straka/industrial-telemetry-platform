import { inject, provideAppInitializer, provideZonelessChangeDetection } from '@angular/core';
import type { ApplicationConfig } from '@angular/core';
import { AppConfigService } from './services/app-config.service';

export const appConfig: ApplicationConfig = {
  providers: [
    provideZonelessChangeDetection(),
    // Resolve the API origin before the root component opens its SignalR connection.
    provideAppInitializer(() => inject(AppConfigService).load()),
  ],
};
