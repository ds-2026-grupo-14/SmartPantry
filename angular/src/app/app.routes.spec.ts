import {
  ApplicationInitStatus,
  Component,
  Pipe,
  PipeTransform,
  input,
  output,
} from '@angular/core';
import { TestBed } from '@angular/core/testing';
import {
  ConfigStateService,
  LocalizationPipe,
  RoutesService,
  authGuard,
  eLayoutType,
  permissionGuard,
} from '@abp/ng.core';
import { of } from 'rxjs';
import { APP_ROUTES } from './app.routes';
import { APP_ROUTE_PROVIDER } from './route.provider';
import { IntegrationMetricsComponent } from './admin/integration-metrics/integration-metrics.component';
import { CatalogComponent } from './catalog/catalog.component';
import { ProductDetailModalComponent } from './catalog/product-detail-modal/product-detail-modal.component';
import { ExternalProductCatalogService, ExternalProductDto } from './proxy/external-product-catalog';
import { ProductService, SaveExternalProductDto } from './proxy/products';
import { MedicalDisclaimerComponent } from './shared/components/medical-disclaimer/medical-disclaimer.component';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined): string {
    return key ?? '';
  }
}

@Component({
  selector: 'app-medical-disclaimer',
  standalone: true,
  template: '',
})
class MockMedicalDisclaimerComponent {
  readonly compact = input<boolean>(false);
}

@Component({
  selector: 'app-product-detail-modal',
  standalone: true,
  template: '',
})
class MockProductDetailModalComponent {
  readonly product = input<ExternalProductDto | null>(null);
  readonly visible = input<boolean>(false);
  readonly isSaving = input<boolean>(false);
  readonly saveSuccessMessage = input<string | null>(null);
  readonly saveError = input<string | null>(null);
  readonly visibleChange = output<boolean>();
  readonly saveProduct = output<SaveExternalProductDto>();
  readonly addToPantry = output<string>();
}

describe('Catalog routing, sidebar menu, and shell component (B1-T06)', () => {
  it('registers the /catalog lazy-loaded route protected by authGuard', async () => {
    const catalogRoute = APP_ROUTES.find(route => route.path === 'catalog');

    expect(catalogRoute).toBeDefined();
    expect(catalogRoute?.canActivate).toContain(authGuard);
    expect(catalogRoute?.loadComponent).toBeTypeOf('function');

    const loadedComponent = await catalogRoute?.loadComponent?.();
    expect(loadedComponent).toBe(CatalogComponent);
  });

  it('registers the ::Menu:Catalog sidebar entry via APP_ROUTE_PROVIDER', async () => {
    const routesServiceMock = {
      add: vi.fn(),
      patch: vi.fn(),
    };
    const configStateMock = {
      getDeep: vi.fn(() => true),
      getDeep$: vi.fn(() => of(true)),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: RoutesService, useValue: routesServiceMock },
        { provide: ConfigStateService, useValue: configStateMock },
        ...APP_ROUTE_PROVIDER,
      ],
    });

    await TestBed.inject(ApplicationInitStatus).donePromise;

    expect(routesServiceMock.add).toHaveBeenCalledTimes(1);
    expect(routesServiceMock.add).toHaveBeenCalledWith(
      expect.arrayContaining([
        expect.objectContaining({
          path: '/catalog',
          name: '::Menu:Catalog',
          iconClass: 'fas fa-search',
          order: 3,
          layout: eLayoutType.application,
        }),
      ]),
    );
  });

  it('renders the CatalogComponent shell with localized title and subtitle', async () => {
    await TestBed.configureTestingModule({
      imports: [CatalogComponent],
      providers: [
        {
          provide: ExternalProductCatalogService,
          useValue: { getByBarcode: vi.fn(), search: vi.fn() },
        },
        {
          provide: ProductService,
          useValue: { saveFromExternal: vi.fn() },
        },
      ],
    })
      .overrideComponent(CatalogComponent, {
        remove: {
          imports: [LocalizationPipe, MedicalDisclaimerComponent, ProductDetailModalComponent],
        },
        add: {
          imports: [
            MockLocalizationPipe,
            MockMedicalDisclaimerComponent,
            MockProductDetailModalComponent,
          ],
        },
      })
      .compileComponents();

    const fixture = TestBed.createComponent(CatalogComponent);
    fixture.detectChanges();

    const element = fixture.nativeElement as HTMLElement;
    expect(element.querySelector('h1')?.textContent?.trim()).toBe('::Catalog:Title');
    expect(element.querySelector('p')?.textContent?.trim()).toBe('::Catalog:Subtitle');
  });

  it('registers /admin/integration-metrics protected by authGuard and permissionGuard', async () => {
    const metricsRoute = APP_ROUTES.find(route => route.path === 'admin/integration-metrics');

    expect(metricsRoute).toBeDefined();
    expect(metricsRoute?.canActivate).toContain(authGuard);
    expect(metricsRoute?.canActivate).toContain(permissionGuard);
    expect(metricsRoute?.data?.['requiredPolicy']).toBe('SmartPantry.IntegrationMetrics');

    const loadedComponent = await metricsRoute?.loadComponent?.();
    expect(loadedComponent).toBe(IntegrationMetricsComponent);
  });

  it('registers ::Menu:IntegrationMetrics sidebar entry restricted by SmartPantry.IntegrationMetrics', async () => {
    const routesServiceMock = {
      add: vi.fn(),
      patch: vi.fn(),
    };
    const configStateMock = {
      getDeep: vi.fn(() => true),
      getDeep$: vi.fn(() => of(true)),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: RoutesService, useValue: routesServiceMock },
        { provide: ConfigStateService, useValue: configStateMock },
        ...APP_ROUTE_PROVIDER,
      ],
    });

    await TestBed.inject(ApplicationInitStatus).donePromise;

    expect(routesServiceMock.add).toHaveBeenCalledWith(
      expect.arrayContaining([
        expect.objectContaining({
          path: '/admin/integration-metrics',
          name: '::Menu:IntegrationMetrics',
          requiredPolicy: 'SmartPantry.IntegrationMetrics',
          layout: eLayoutType.application,
        }),
      ]),
    );
  });

  it('registers a wildcard fallback route redirecting unknown paths to home', () => {
    const lastRoute = APP_ROUTES[APP_ROUTES.length - 1];
    expect(lastRoute).toEqual({
      path: '**',
      redirectTo: '',
    });
  });
});
