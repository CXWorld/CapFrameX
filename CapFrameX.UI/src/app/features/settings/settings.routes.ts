import { Routes } from '@angular/router';

import { AboutPage } from './about-page';
import { AggregationPage } from './aggregation-page';
import { AnalysisPage } from './analysis-page';
import { AppearancePage } from './appearance-page';
import { CapturePage } from './capture-page';
import { McpPage } from './mcp-page';
import { PathsPage } from './paths-page';
import { ReportPage } from './report-page';
import { SensorsPage } from './sensors-page';
import { SettingsView } from './settings-view';
import { UpdatesPage } from './updates-page';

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
      { path: 'capture', component: CapturePage },
      { path: 'analysis', component: AnalysisPage },
      { path: 'aggregation', component: AggregationPage },
      { path: 'report', component: ReportPage },
      { path: 'sensors', component: SensorsPage },
      { path: 'paths', component: PathsPage },
      { path: 'mcp', component: McpPage },
      { path: 'updates', component: UpdatesPage },
      { path: 'about', component: AboutPage },
      { path: '**', redirectTo: 'appearance' },
    ],
  },
];
