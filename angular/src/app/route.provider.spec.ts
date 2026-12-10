import { TestBed } from '@angular/core/testing';
import { ABP, ConfigStateService, RoutesService } from '@abp/ng.core';
import { BehaviorSubject } from 'rxjs';
import { configureRoutes } from './route.provider';

describe('APP_ROUTE_PROVIDER', () => {
  it('should hide authenticated menu routes while logged out without redundant initial patches and reveal them on login', () => {
    const isAuthenticated$ = new BehaviorSubject<boolean | undefined>(false);
    const addedRoutes: ABP.Route[] = [];
    const patchedCalls: Array<{ name: string; props: Partial<ABP.Route> }> = [];

    const routesServiceMock = {
      add: vi.fn((items: ABP.Route[]) => addedRoutes.push(...items)),
      patch: vi.fn((name: string, props: Partial<ABP.Route>) => {
        patchedCalls.push({ name, props });
      }),
    };

    const configStateMock = {
      getDeep: vi.fn(() => isAuthenticated$.value),
      getDeep$: vi.fn(() => isAuthenticated$.asObservable()),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: RoutesService, useValue: routesServiceMock },
        { provide: ConfigStateService, useValue: configStateMock },
      ],
    });

    TestBed.runInInjectionContext(() => {
      configureRoutes();
    });

    const homeRoute = addedRoutes.find(r => r.name === '::Menu:Home');
    const pantryRoute = addedRoutes.find(r => r.name === '::Menu:MyPantry');
    const catalogRoute = addedRoutes.find(r => r.name === '::Menu:Catalog');
    const preferencesRoute = addedRoutes.find(r => r.name === '::Menu:Preferences');

    expect(homeRoute?.invisible).toBeUndefined();
    expect(pantryRoute?.invisible).toBe(true);
    expect(catalogRoute?.invisible).toBe(true);
    expect(preferencesRoute?.invisible).toBe(true);
    expect(patchedCalls).toEqual([]);

    isAuthenticated$.next(true);

    expect(patchedCalls).toEqual([
      { name: '::Menu:MyPantry', props: { invisible: false } },
      { name: '::Menu:Catalog', props: { invisible: false } },
      { name: '::Menu:Preferences', props: { invisible: false } },
    ]);

    patchedCalls.length = 0;
    isAuthenticated$.next(true);
    expect(patchedCalls).toEqual([]);

    isAuthenticated$.next(undefined);

    expect(patchedCalls).toEqual([
      { name: '::Menu:MyPantry', props: { invisible: true } },
      { name: '::Menu:Catalog', props: { invisible: true } },
      { name: '::Menu:Preferences', props: { invisible: true } },
    ]);
  });

  it('should render authenticated menu routes immediately when starting logged in and hide them on logout', () => {
    const isAuthenticated$ = new BehaviorSubject<boolean>(true);
    const addedRoutes: ABP.Route[] = [];
    const patchedCalls: Array<{ name: string; props: Partial<ABP.Route> }> = [];

    const routesServiceMock = {
      add: vi.fn((items: ABP.Route[]) => addedRoutes.push(...items)),
      patch: vi.fn((name: string, props: Partial<ABP.Route>) => {
        patchedCalls.push({ name, props });
      }),
    };

    const configStateMock = {
      getDeep: vi.fn(() => isAuthenticated$.value),
      getDeep$: vi.fn(() => isAuthenticated$.asObservable()),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: RoutesService, useValue: routesServiceMock },
        { provide: ConfigStateService, useValue: configStateMock },
      ],
    });

    TestBed.runInInjectionContext(() => {
      configureRoutes();
    });

    expect(addedRoutes.find(r => r.name === '::Menu:MyPantry')?.invisible).toBe(false);
    expect(addedRoutes.find(r => r.name === '::Menu:Catalog')?.invisible).toBe(false);
    expect(addedRoutes.find(r => r.name === '::Menu:Preferences')?.invisible).toBe(false);
    expect(patchedCalls).toEqual([]);

    isAuthenticated$.next(false);

    expect(patchedCalls).toEqual([
      { name: '::Menu:MyPantry', props: { invisible: true } },
      { name: '::Menu:Catalog', props: { invisible: true } },
      { name: '::Menu:Preferences', props: { invisible: true } },
    ]);
  });
});
