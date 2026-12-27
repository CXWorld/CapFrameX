import { Routes } from '@angular/router';

import { toModeStart } from './core/shell/app-mode';
import { CONTEXT_LIST } from './core/shell/context-list';

/**
 * One lazy route per rail item, in the order the rail shows them.
 *
 * Lazy from the start rather than later: the analysis view pulls in a charting library and the
 * overlay editor a preview renderer, and neither belongs in the bundle somebody waits for before
 * the window appears.
 */
/**
 * The kit's showcase, for whoever builds a view. `ngDevMode` is a constant the production build
 * sets to false, so neither the route nor its chunk is part of what ships.
 */
const DEV_ROUTES: Routes = ngDevMode
  ? [{ path: 'dev/kit', title: 'Kit', loadComponent: () => import('./dev/kit-view').then((m) => m.KitView) }]
  : [];

export const routes: Routes = [
  { path: '', pathMatch: 'full', redirectTo: toModeStart },
  ...DEV_ROUTES,
  {
    path: 'capture',
    title: 'Capture',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/capture/capture-view').then((m) => m.CaptureView),
  },
  {
    path: 'analysis',
    title: 'Analysis',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/analysis/analysis-view').then((m) => m.AnalysisView),
  },
  {
    path: 'overlay',
    title: 'Overlay',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/overlay/overlay-view').then((m) => m.OverlayView),
  },
  {
    path: 'overlay/edit/:profileId',
    title: 'Edit overlay',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/overlay/editor/editor-view').then((m) => m.OverlayEditorView),
  },
  {
    path: 'comparison',
    title: 'Comparison',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/comparison/comparison-view').then((m) => m.ComparisonView),
  },
  {
    path: 'aggregation',
    title: 'Aggregation',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/aggregation/aggregation-view').then((m) => m.AggregationView),
  },
  {
    path: 'sensor',
    title: 'Sensor',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/sensor/sensor-view').then((m) => m.SensorView),
  },
  {
    path: 'report',
    title: 'Report',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/report/report-view').then((m) => m.ReportView),
  },
  {
    path: 'share',
    title: 'Share',
    data: { [CONTEXT_LIST]: true },
    loadComponent: () => import('./features/share/share-view').then((m) => m.ShareView),
  },
  {
    path: 'settings',
    title: 'Settings',
    data: { [CONTEXT_LIST]: true },
    loadChildren: () => import('./features/settings/settings.routes').then((m) => m.SETTINGS_ROUTES),
  },
  { path: '**', redirectTo: toModeStart },
];
