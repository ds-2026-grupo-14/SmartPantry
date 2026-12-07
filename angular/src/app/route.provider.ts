import { RoutesService, eLayoutType } from '@abp/ng.core';
import { inject, provideAppInitializer } from '@angular/core';

export const APP_ROUTE_PROVIDER = [
  provideAppInitializer(() => {
    configureRoutes();
  }),
];

function configureRoutes() {
  const routes = inject(RoutesService);
  routes.add([
    {
      path: '/',
      name: '::Menu:Home',
      iconClass: 'fas fa-home',
      order: 1,
      layout: eLayoutType.application,
    },
    {
      path: '/pantry',
      name: '::Menu:MyPantry',
      iconClass: 'fas fa-box-open',
      order: 2,
      layout: eLayoutType.application,
    },
    {
      path: '/catalog',
      name: '::Menu:Catalog',
      iconClass: 'fas fa-search',
      order: 3,
      layout: eLayoutType.application,
    },
    {
      path: '/preferences',
      name: '::Menu:Preferences',
      iconClass: 'fas fa-sliders-h',
      order: 4,
      layout: eLayoutType.application,
    },
    {
      path: '/admin/integration-metrics',
      name: '::Menu:IntegrationMetrics',
      iconClass: 'fas fa-chart-line',
      order: 5,
      layout: eLayoutType.application,
      requiredPolicy: 'SmartPantry.IntegrationMetrics',
    },
  ]);
}
