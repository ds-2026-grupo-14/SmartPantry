import { ConfigStateService, RoutesService, eLayoutType } from '@abp/ng.core';
import { DestroyRef, inject, provideAppInitializer } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { distinctUntilChanged, map, skip, startWith } from 'rxjs';

const AUTHENTICATED_MENU_NAMES: ReadonlyArray<string> = [
  '::Menu:MyPantry',
  '::Menu:Catalog',
  '::Menu:Preferences',
];

export const APP_ROUTE_PROVIDER = [
  provideAppInitializer(() => {
    configureRoutes();
  }),
];

export function configureRoutes() {
  const routes = inject(RoutesService);
  const configState = inject(ConfigStateService);
  const destroyRef = inject(DestroyRef);

  const initiallyAuthenticated = Boolean(configState.getDeep('currentUser.isAuthenticated'));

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
      invisible: !initiallyAuthenticated,
    },
    {
      path: '/catalog',
      name: '::Menu:Catalog',
      iconClass: 'fas fa-search',
      order: 3,
      layout: eLayoutType.application,
      invisible: !initiallyAuthenticated,
    },
    {
      path: '/preferences',
      name: '::Menu:Preferences',
      iconClass: 'fas fa-sliders-h',
      order: 4,
      layout: eLayoutType.application,
      invisible: !initiallyAuthenticated,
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

  configState
    .getDeep$('currentUser.isAuthenticated')
    .pipe(
      map(value => Boolean(value)),
      startWith(initiallyAuthenticated),
      distinctUntilChanged(),
      skip(1),
      takeUntilDestroyed(destroyRef),
    )
    .subscribe(isAuthenticated => {
      for (const routeName of AUTHENTICATED_MENU_NAMES) {
        routes.patch(routeName, { invisible: !isAuthenticated });
      }
    });
}
