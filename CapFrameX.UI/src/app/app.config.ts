import { provideHttpClient, withInterceptors } from '@angular/common/http';
import {
  ApplicationConfig,
  DOCUMENT,
  inject,
  provideAppInitializer,
  provideBrowserGlobalErrorListeners,
  provideZonelessChangeDetection,
} from '@angular/core';
import { TitleStrategy, provideRouter, withComponentInputBinding } from '@angular/router';

import { RUNTIME_CONFIG, readRuntimeConfig } from './core/config/runtime-config';
import { takeDecimalCommas } from './core/decimal-comma';
import { Skin } from './core/host/skin';
import { apiInterceptor } from './core/http/api.interceptor';
import { AppSettings } from './core/settings/app-settings';
import { AppMode, withAppModes } from './core/shell/app-mode';
import { WindowTitle } from './core/shell/window-title';
import { Theme } from './core/theme/theme';
import { CrashReport } from './features/crash-report/crash-report';
import { Welcome } from './features/welcome/welcome';
import { routes } from './app.routes';

export const appConfig: ApplicationConfig = {
  providers: [
    provideBrowserGlobalErrorListeners(),

    // Zoneless: every view in this application is driven by signals, and the live ones update
    // several times a second. Zone.js would re-check the whole tree on every timer the charts use.
    provideZonelessChangeDetection(),

    // The app mode decides which views can be opened at all (UI plan 4a): the routes of the rail
    // entries it hides do not match.
    provideRouter(withAppModes(routes), withComponentInputBinding()),
    { provide: TitleStrategy, useExisting: WindowTitle },

    // The interceptor is what turns '/api/...' into a request the service accepts, so no caller
    // has to know the base URL or the token.
    provideHttpClient(withInterceptors([apiInterceptor])),

    { provide: RUNTIME_CONFIG, useFactory: () => readRuntimeConfig() },

    // The look is decided before the first view is drawn, not when something happens to ask: the
    // theme, the skin and the app mode put their attributes on the root element, and the settings
    // tell all three what the user chose as soon as the service answers.
    provideAppInitializer(() => {
      inject(Theme);
      inject(Skin);
      inject(AppSettings);
      inject(AppMode);

      // Somebody who starts CapFrameX for the first time is asked two things, whichever window that is.
      inject(Welcome);

      // And after an end with an error, whether its report may be sent.
      inject(CrashReport);

      takeDecimalCommas(inject(DOCUMENT));
    }),
  ],
};
