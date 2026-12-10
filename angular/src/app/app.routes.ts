import { authGuard, permissionGuard } from '@abp/ng.core';
import { Routes } from '@angular/router';

export const APP_ROUTES: Routes = [
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () => import('./home/home.component').then(c => c.HomeComponent),
  },
  {
    path: 'account',
    loadChildren: () => import('@abp/ng.account').then(c => c.createRoutes()),
  },
  {
    path: 'identity',
    loadChildren: () => import('@abp/ng.identity').then(c => c.createRoutes()),
  },
  {
    path: 'setting-management',
    loadChildren: () => import('@abp/ng.setting-management').then(c => c.createRoutes()),
  },
  {
    path: 'pantry',
    loadComponent: () => import('./pantry/pantry.component').then(c => c.PantryComponent),
    canActivate: [authGuard],
  },
  {
    path: 'catalog',
    loadComponent: () => import('./catalog/catalog.component').then(c => c.CatalogComponent),
    canActivate: [authGuard],
  },
  {
    path: 'preferences',
    loadComponent: () =>
      import('./preferences/preferences.component').then(c => c.PreferencesComponent),
    canActivate: [authGuard],
  },
  {
    path: 'admin/integration-metrics',
    loadComponent: () =>
      import('./admin/integration-metrics/integration-metrics.component').then(
        c => c.IntegrationMetricsComponent,
      ),
    canActivate: [authGuard, permissionGuard],
    data: {
      requiredPolicy: 'SmartPantry.IntegrationMetrics',
    },
  },
  {
    path: '**',
    redirectTo: '',
  },
];
