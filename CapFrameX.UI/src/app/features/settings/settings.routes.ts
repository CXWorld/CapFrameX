import { Routes } from '@angular/router';

import { AboutPage } from './about-page';
import { AnalysisPage } from './analysis-page';
import { AppearancePage } from './appearance-page';
import { PathsPage } from './paths-page';
import { SettingsView } from './settings-view';

/**
 * The settings, a page per category (`/settings/appearance`, ...).
 *
 * The pages carry no title of their own: the window and the header say "Settings", and the page's
 * name is its heading. One chunk for the whole view; its pages are small.
 */
export const SETTINGS_ROUTES: Routes = [
  {
    path: '',
    component: SettingsView,
    children: [
      { path: '', pathMatch: 'full', redirectTo: 'appearance' },
      { path: 'appearance', component: AppearancePage },
      { path: 'analysis', component: AnalysisPage },
      { path: 'paths', component: PathsPage },
      { path: 'about', component: AboutPage },
      { path: '**', redirectTo: 'appearance' },
    ],
  },
];
