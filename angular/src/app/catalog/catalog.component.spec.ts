import { ComponentFixture, TestBed } from '@angular/core/testing';
import {
  Component,
  ContentChild,
  Directive,
  EventEmitter,
  Input,
  Output,
  Pipe,
  PipeTransform,
  TemplateRef,
} from '@angular/core';
import { NgTemplateOutlet } from '@angular/common';
import { FormControl } from '@angular/forms';
import { By } from '@angular/platform-browser';
import { Router } from '@angular/router';
import { NgbModalOptions } from '@ng-bootstrap/ng-bootstrap';
import { Subject, of, throwError } from 'rxjs';
import { LocalizationPipe } from '@abp/ng.core';
import { ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import {
  ExternalProductCatalogService,
  ExternalProductDto,
  ExternalProductQueryStatus,
  ExternalProductResultDto,
  ExternalProductSearchResultDto,
} from '../proxy/external-product-catalog';
import { DietaryVerificationStatus } from '../proxy/preferences';
import { ItemCategory, ProductDto, ProductService } from '../proxy/products';
import { DietaryAlertComponent } from '../shared/components/dietary-alert/dietary-alert.component';
import { MedicalDisclaimerComponent } from '../shared/components/medical-disclaimer/medical-disclaimer.component';
import { CatalogComponent } from './catalog.component';
import { ManualProductModalComponent } from './manual-product-modal/manual-product-modal.component';
import { ProductDetailModalComponent } from './product-detail-modal/product-detail-modal.component';
import {
  CATALOG_PAGE_SIZE,
  DUPLICATE_PRODUCT_BARCODE_ERROR_CODE,
  MAX_SEARCH_QUERY_LENGTH,
  MIN_SEARCH_QUERY_LENGTH,
  extractAbpErrorCode,
  getDietaryAlertClass,
  getDietaryBadgeClass,
  getDietaryStatusLocalizationKey,
  getNormalizedNutriScore,
  getNovaGroupBadgeClass,
  getNutriScoreBadgeClass,
  getValidNovaGroup,
  hasNonEmptyText,
  normalizeOptionalText,
  trimmedBarcodeValidator,
  trimmedMaxLengthValidator,
  trimmedMinLengthValidator,
  trimmedRequiredValidator,
} from './catalog.helpers';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined, ...params: string[]): string {
    if (!key) {
      return '';
    }
    return params.length > 0 ? `${key}:${params.join('|')}` : key;
  }
}

@Component({
  selector: 'abp-modal',
  standalone: true,
  imports: [NgTemplateOutlet],
  template: `
    @if (visible) {
      <div class="mock-modal">
        @if (headerTemplate) {
          <div class="mock-modal-header">
            <ng-container *ngTemplateOutlet="headerTemplate" />
          </div>
        }
        @if (bodyTemplate) {
          <div class="mock-modal-body">
            <ng-container *ngTemplateOutlet="bodyTemplate" />
          </div>
        }
        @if (footerTemplate) {
          <div class="mock-modal-footer">
            <ng-container *ngTemplateOutlet="footerTemplate" />
          </div>
        }
      </div>
    }
  `,
})
class MockModalComponent {
  @Input() visible = false;
  @Input() busy = false;
  @Input() options?: NgbModalOptions;
  @Input() suppressUnsavedChangesWarning = false;
  @Output() visibleChange = new EventEmitter<boolean>();
  @ContentChild('abpHeader', { read: TemplateRef }) headerTemplate?: TemplateRef<unknown>;
  @ContentChild('abpBody', { read: TemplateRef }) bodyTemplate?: TemplateRef<unknown>;
  @ContentChild('abpFooter', { read: TemplateRef }) footerTemplate?: TemplateRef<unknown>;
}

@Directive({
  selector: '[abpClose]',
  standalone: true,
})
class MockModalCloseDirective {}

describe('CatalogComponent (B1-T08)', () => {
  let fixture: ComponentFixture<CatalogComponent>;
  let component: CatalogComponent;
  let externalCatalogServiceMock: {
    getByBarcode: ReturnType<typeof vi.fn>;
    search: ReturnType<typeof vi.fn>;
  };
  let productServiceMock: {
    saveFromExternal: ReturnType<typeof vi.fn>;
    createManual: ReturnType<typeof vi.fn>;
  };

  const fullProduct: ExternalProductDto = {
    barcode: '7790895000997',
    name: 'Whole Milk',
    brand: 'La Serenisima',
    quantity: '1 L',
    category: 'Dairy, Milk',
    ingredients: 'Whole cow milk, vitamin A, vitamin D',
    allergens: 'Milk',
    imageUrl: 'https://images.openfoodfacts.org/milk.jpg',
    nutriScore: 'b',
    novaGroup: 1,
    internalProductId: null,
    dietaryEvaluation: {
      verificationStatus: DietaryVerificationStatus.NotConfigured,
      matchedTerms: [],
      informationalMessage: null,
    },
  };

  const incompleteProduct: ExternalProductDto = {
    barcode: '7790000000001',
    name: null,
    brand: null,
    quantity: null,
    category: null,
    ingredients: null,
    allergens: null,
    imageUrl: null,
    nutriScore: null,
    novaGroup: null,
    internalProductId: null,
    dietaryEvaluation: {
      verificationStatus: DietaryVerificationStatus.Unverifiable,
      matchedTerms: [],
      informationalMessage: 'Missing ingredients data',
    },
  };

  function createSearchPageProducts(count: number, offset = 0): ExternalProductDto[] {
    return Array.from({ length: count }, (_, idx) => {
      const num = offset + idx + 1;
      return {
        barcode: `779000000${String(num).padStart(4, '0')}`,
        name: `Product ${num}`,
        brand: `Brand ${num}`,
        quantity: '500 g',
        category: 'Dry goods',
        ingredients: 'Wheat flour, water',
        allergens: 'Gluten',
        imageUrl: `https://images.openfoodfacts.org/product-${num}.jpg`,
        nutriScore: 'A',
        novaGroup: 2,
        internalProductId: null,
        dietaryEvaluation: {
          verificationStatus: DietaryVerificationStatus.NotConfigured,
          matchedTerms: [],
          informationalMessage: null,
        },
      };
    });
  }

  beforeEach(async () => {
    externalCatalogServiceMock = {
      getByBarcode: vi.fn(),
      search: vi.fn(),
    };

    productServiceMock = {
      saveFromExternal: vi.fn(),
      createManual: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [CatalogComponent],
      providers: [
        { provide: ExternalProductCatalogService, useValue: externalCatalogServiceMock },
        { provide: ProductService, useValue: productServiceMock },
      ],
    })
      .overrideComponent(CatalogComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .overrideComponent(MedicalDisclaimerComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .overrideComponent(DietaryAlertComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .overrideComponent(ProductDetailModalComponent, {
        remove: { imports: [LocalizationPipe, ModalComponent, ModalCloseDirective] },
        add: { imports: [MockLocalizationPipe, MockModalComponent, MockModalCloseDirective] },
      })
      .overrideComponent(ManualProductModalComponent, {
        remove: { imports: [LocalizationPipe, ModalComponent, ModalCloseDirective] },
        add: { imports: [MockLocalizationPipe, MockModalComponent, MockModalCloseDirective] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(CatalogComponent);
    component = fixture.componentInstance;
    fixture.detectChanges();
  });

  // 1. Initial idle state and BR-001 medical disclaimer
  it('should start in idle barcode mode and render the ethical medical disclaimer (BR-001)', () => {
    expect(component.searchMode()).toBe('barcode');
    expect(component.viewStatus()).toBe('idle');
    expect(component.products()).toEqual([]);

    const compiled = fixture.nativeElement as HTMLElement;
    const disclaimer = compiled.querySelector('aside.medical-disclaimer[role="note"]');
    expect(disclaimer).not.toBeNull();
    expect(disclaimer?.textContent).toContain('::Catalog:MedicalDisclaimer');
    expect(compiled.querySelector('#catalog-barcode-input')).not.toBeNull();
  });

  // 2. Barcode search success (Found, RF-05) -> loading -> results -> open detail modal
  it('should show loading state, render product card on barcode Found, and open the detail modal (RF-05)', () => {
    const response$ = new Subject<ExternalProductResultDto>();
    externalCatalogServiceMock.getByBarcode.mockReturnValue(response$.asObservable());

    component.barcodeForm.controls.barcode.setValue('  7790895000997  ');
    component.searchByBarcode();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.getByBarcode).toHaveBeenCalledWith(
      { barcode: '7790895000997' },
      { skipHandleError: true },
    );
    expect(component.viewStatus()).toBe('loading');

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.spinner-border')).not.toBeNull();
    expect(compiled.textContent).toContain('::Catalog:Loading');

    response$.next({
      status: ExternalProductQueryStatus.Found,
      product: fullProduct,
    });
    response$.complete();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.queryStatus()).toBe(ExternalProductQueryStatus.Found);
    expect(component.products()).toEqual([fullProduct]);
    expect(component.totalCount()).toBe(1);

    const cards = compiled.querySelectorAll('article.catalog-product-card');
    expect(cards.length).toBe(1);
    expect(cards[0].textContent).toContain('Whole Milk');
    expect(cards[0].textContent).toContain('La Serenisima');
    expect(cards[0].textContent).toContain('1 L');
    expect(cards[0].textContent).toContain('7790895000997');
    expect(cards[0].textContent).toContain('::Catalog:NutriScore B');
    expect(cards[0].textContent).toContain('::Catalog:NovaGroup 1');

    const detailBtn = cards[0].querySelector<HTMLButtonElement>('button.btn-outline-primary');
    expect(detailBtn).not.toBeNull();
    detailBtn?.click();
    fixture.detectChanges();

    expect(component.isDetailModalOpen()).toBe(true);
    expect(component.selectedProduct()).toEqual(fullProduct);
    const modal = compiled.querySelector('.mock-modal');
    expect(modal).not.toBeNull();
    expect(modal?.textContent).toContain('Whole Milk');
    expect(modal?.textContent).toContain('Whole cow milk, vitamin A, vitamin D');
    expect(modal?.textContent).toContain('Milk');
  });

  // 3. Paginated text search (Found, RF-06) + ngb-pagination page transition
  it('should send paginated text search params, render grid, and load page 2 via ngb-pagination (RF-06)', async () => {
    const page1Items = createSearchPageProducts(CATALOG_PAGE_SIZE, 0);
    const page2Items = createSearchPageProducts(CATALOG_PAGE_SIZE, CATALOG_PAGE_SIZE);

    externalCatalogServiceMock.search
      .mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.Found,
          results: { items: page1Items, totalCount: 25 },
        }),
      )
      .mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.Found,
          results: { items: page2Items, totalCount: 25 },
        }),
      );

    component.selectMode('text');
    fixture.detectChanges();

    component.textForm.controls.query.setValue('  oatmeal  ');
    component.searchByText();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.search).toHaveBeenNthCalledWith(
      1,
      { query: 'oatmeal', skipCount: 0, maxResultCount: CATALOG_PAGE_SIZE },
      { skipHandleError: true },
    );
    expect(component.viewStatus()).toBe('results');
    expect(component.totalCount()).toBe(25);
    expect(component.page()).toBe(1);

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelectorAll('article.catalog-product-card').length).toBe(CATALOG_PAGE_SIZE);
    expect(compiled.textContent).toContain('Product 1');

    const pagination = compiled.querySelector('ngb-pagination');
    expect(pagination).not.toBeNull();

    const page2Link = Array.from(pagination?.querySelectorAll('a.page-link') ?? []).find(
      link => link.textContent?.trim() === '2',
    ) as HTMLAnchorElement | undefined;
    expect(page2Link).toBeDefined();

    // NgbPagination emits pageChange via async EventEmitter(true)
    page2Link?.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(component.page()).toBe(2);
    expect(externalCatalogServiceMock.search).toHaveBeenNthCalledWith(
      2,
      { query: 'oatmeal', skipCount: CATALOG_PAGE_SIZE, maxResultCount: CATALOG_PAGE_SIZE },
      { skipHandleError: true },
    );
    expect(compiled.textContent).toContain('Product 11');
  });

  // 4. NotFound & empty search results without console errors
  it('should render localized empty state for NotFound and empty results without console errors', () => {
    const consoleErrorSpy = vi.spyOn(console, 'error').mockImplementation(() => undefined);

    try {
      // Barcode NotFound
      externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
        of<ExternalProductResultDto>({
          status: ExternalProductQueryStatus.NotFound,
          product: null,
        }),
      );

      component.barcodeForm.controls.barcode.setValue('9999999999999');
      component.searchByBarcode();
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      expect(component.viewStatus()).toBe('empty');
      expect(component.queryStatus()).toBe(ExternalProductQueryStatus.NotFound);
      expect(compiled.querySelector('.alert-info[role="status"]')?.textContent).toContain(
        '::Catalog:NotFound',
      );
      expect(compiled.querySelectorAll('article.catalog-product-card').length).toBe(0);

      // Barcode Found with null product falls back to empty
      externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
        of<ExternalProductResultDto>({
          status: ExternalProductQueryStatus.Found,
          product: null,
        }),
      );
      component.searchByBarcode();
      fixture.detectChanges();
      expect(component.viewStatus()).toBe('empty');

      // Text search NotFound
      component.selectMode('text');
      fixture.detectChanges();

      externalCatalogServiceMock.search.mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.NotFound,
          results: { items: [], totalCount: 0 },
        }),
      );

      component.textForm.controls.query.setValue('nonexistent');
      component.searchByText();
      fixture.detectChanges();

      expect(component.viewStatus()).toBe('empty');
      expect(compiled.querySelector('.alert-info[role="status"]')?.textContent).toContain(
        '::Catalog:EmptyResults',
      );

      // Text search Found with empty items array transitions to empty
      externalCatalogServiceMock.search.mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.Found,
          results: { items: [], totalCount: 0 },
        }),
      );

      component.searchByText();
      fixture.detectChanges();

      expect(component.viewStatus()).toBe('empty');
      expect(component.queryStatus()).toBe(ExternalProductQueryStatus.NotFound);
      expect(consoleErrorSpy).not.toHaveBeenCalled();
    } finally {
      consoleErrorSpy.mockRestore();
    }
  });

  // 5. RateLimitExceeded, ServiceUnavailable, network error, and retry()
  it('should display contextual alerts for RateLimitExceeded, ServiceUnavailable, and network error, and recover on retry()', () => {
    const compiled = fixture.nativeElement as HTMLElement;

    // RateLimitExceeded on barcode search
    externalCatalogServiceMock.getByBarcode
      .mockReturnValueOnce(
        of<ExternalProductResultDto>({
          status: ExternalProductQueryStatus.RateLimitExceeded,
          product: null,
        }),
      )
      .mockReturnValueOnce(
        of<ExternalProductResultDto>({
          status: ExternalProductQueryStatus.Found,
          product: fullProduct,
        }),
      );

    component.barcodeForm.controls.barcode.setValue('7790895000997');
    component.searchByBarcode();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(component.queryStatus()).toBe(ExternalProductQueryStatus.RateLimitExceeded);
    expect(component.products()).toEqual([]);
    expect(component.totalCount()).toBe(0);
    expect(compiled.querySelector('.alert-danger[role="alert"]')?.textContent).toContain(
      '::Catalog:RateLimitExceeded',
    );

    const retryBtn = compiled.querySelector<HTMLButtonElement>('.alert-danger button');
    expect(retryBtn).not.toBeNull();
    retryBtn?.click();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.getByBarcode).toHaveBeenCalledTimes(2);
    expect(component.viewStatus()).toBe('results');
    expect(component.products()).toEqual([fullProduct]);

    // ServiceUnavailable on text search
    component.selectMode('text');
    fixture.detectChanges();

    externalCatalogServiceMock.search
      .mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.ServiceUnavailable,
          results: { items: [], totalCount: 0 },
        }),
      )
      .mockReturnValueOnce(throwError(() => new Error('Network down')))
      .mockReturnValueOnce(
        of<ExternalProductSearchResultDto>({
          status: ExternalProductQueryStatus.Found,
          results: { items: [fullProduct], totalCount: 1 },
        }),
      );

    component.textForm.controls.query.setValue('milk');
    component.searchByText();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(component.queryStatus()).toBe(ExternalProductQueryStatus.ServiceUnavailable);
    expect(compiled.querySelector('.alert-danger[role="alert"]')?.textContent).toContain(
      '::Catalog:ServiceUnavailable',
    );

    // Retry triggers network error
    component.retry();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(component.queryStatus()).toBeNull();
    expect(compiled.querySelector('.alert-danger[role="alert"]')?.textContent).toContain(
      '::Catalog:NetworkError',
    );

    // Retry recovers results
    component.retry();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.products()).toEqual([fullProduct]);
  });

  // 6. Form validation blocks submit
  it('should block submission and show localized validation feedback for invalid barcode and text queries', () => {
    const compiled = fixture.nativeElement as HTMLElement;
    const barcodeInput = compiled.querySelector<HTMLInputElement>('#catalog-barcode-input');
    expect(barcodeInput).not.toBeNull();

    // Empty / whitespace barcode
    barcodeInput!.value = '   ';
    barcodeInput!.dispatchEvent(new Event('input'));
    component.searchByBarcode();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.getByBarcode).not.toHaveBeenCalled();
    expect(compiled.textContent).toContain('::Catalog:Validation:BarcodeRequired');

    // Non-numeric barcode
    barcodeInput!.value = 'ABC-123';
    barcodeInput!.dispatchEvent(new Event('input'));
    component.searchByBarcode();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.getByBarcode).not.toHaveBeenCalled();
    expect(compiled.textContent).toContain('::Catalog:Validation:BarcodeFormat');

    // Switch to text mode
    component.selectMode('text');
    fixture.detectChanges();

    const textInput = compiled.querySelector<HTMLInputElement>('#catalog-text-input');
    expect(textInput).not.toBeNull();

    // Whitespace-only query
    textInput!.value = '   ';
    textInput!.dispatchEvent(new Event('input'));
    component.searchByText();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.search).not.toHaveBeenCalled();
    expect(compiled.textContent).toContain('::Catalog:Validation:QueryRequired');

    // Too short query (< 2 chars after trim)
    textInput!.value = ' a ';
    textInput!.dispatchEvent(new Event('input'));
    component.searchByText();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.search).not.toHaveBeenCalled();
    expect(compiled.textContent).toContain('::Catalog:Validation:QueryMinLength');

    // Too long query (> 100 chars)
    textInput!.value = 'a'.repeat(MAX_SEARCH_QUERY_LENGTH + 1);
    textInput!.dispatchEvent(new Event('input'));
    component.searchByText();
    fixture.detectChanges();

    expect(externalCatalogServiceMock.search).not.toHaveBeenCalled();
    expect(compiled.textContent).toContain('::Catalog:Validation:QueryMaxLength');
  });

  // 7. switchMap cancellation on new search and mode switch
  it('should cancel in-flight requests via switchMap when issuing a new search or switching tabs', () => {
    const firstRequest$ = new Subject<ExternalProductResultDto>();
    const secondRequest$ = new Subject<ExternalProductResultDto>();
    externalCatalogServiceMock.getByBarcode
      .mockReturnValueOnce(firstRequest$.asObservable())
      .mockReturnValueOnce(secondRequest$.asObservable());

    component.barcodeForm.controls.barcode.setValue('11111111');
    component.searchByBarcode();
    expect(component.viewStatus()).toBe('loading');

    // Fire a second request before the first completes
    component.barcodeForm.controls.barcode.setValue('7790895000997');
    component.searchByBarcode();

    // Late emission from the first request must be ignored
    firstRequest$.next({
      status: ExternalProductQueryStatus.NotFound,
      product: null,
    });
    expect(component.viewStatus()).toBe('loading');

    secondRequest$.next({
      status: ExternalProductQueryStatus.Found,
      product: fullProduct,
    });
    expect(component.viewStatus()).toBe('results');
    expect(component.products()).toEqual([fullProduct]);

    // Start a third request and switch mode before it resolves
    const thirdRequest$ = new Subject<ExternalProductResultDto>();
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(thirdRequest$.asObservable());
    component.searchByBarcode();
    expect(component.viewStatus()).toBe('loading');

    component.selectMode('text');
    expect(component.searchMode()).toBe('text');
    expect(component.viewStatus()).toBe('idle');
    expect(component.products()).toEqual([]);

    thirdRequest$.next({
      status: ExternalProductQueryStatus.Found,
      product: fullProduct,
    });
    expect(component.viewStatus()).toBe('idle');
    expect(component.products()).toEqual([]);
  });

  // 8. Incomplete data (RF-09, BR-002) and broken image fallback
  it('should explicitly render NotSpecified and NoImageAvailable for null fields and broken images (RF-09, BR-002)', () => {
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
      of<ExternalProductResultDto>({
        status: ExternalProductQueryStatus.Found,
        product: incompleteProduct,
      }),
    );

    component.barcodeForm.controls.barcode.setValue('7790000000001');
    component.searchByBarcode();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const card = compiled.querySelector('article.catalog-product-card');
    expect(card).not.toBeNull();
    expect(card?.textContent).toContain('::Catalog:NoImageAvailable');
    expect(card?.textContent).toContain('::Catalog:NotSpecified');

    // Open detail modal for incomplete product
    component.openDetail(incompleteProduct);
    fixture.detectChanges();

    const modal = compiled.querySelector('.mock-modal');
    expect(modal).not.toBeNull();
    expect(modal?.textContent).toContain('::Catalog:NoImageAvailable');
    // Header name + brand + quantity + externalCategories + nutriScore + novaGroup + ingredients + allergens = 8 fields
    const notSpecifiedMatches = modal?.textContent?.match(/::Catalog:NotSpecified/g) ?? [];
    expect(notSpecifiedMatches.length).toBeGreaterThanOrEqual(8);
    expect(modal?.querySelector('aside.medical-disclaimer[role="note"]')).not.toBeNull();

    // Verify broken image fallback on both card and modal when imageUrl fails to load
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
      of<ExternalProductResultDto>({
        status: ExternalProductQueryStatus.Found,
        product: fullProduct,
      }),
    );
    component.onDetailModalVisibleChange(false);
    component.barcodeForm.controls.barcode.setValue('7790895000997');
    component.searchByBarcode();
    fixture.detectChanges();

    const cardImg = compiled.querySelector<HTMLImageElement>('img.catalog-card-image');
    expect(cardImg).not.toBeNull();
    cardImg?.dispatchEvent(new Event('error'));
    fixture.detectChanges();

    expect(compiled.querySelector('img.catalog-card-image')).toBeNull();
    expect(compiled.querySelector('article.catalog-product-card')?.textContent).toContain(
      '::Catalog:NoImageAvailable',
    );

    component.openDetail(fullProduct);
    fixture.detectChanges();
    const modalImg = compiled.querySelector<HTMLImageElement>('img.product-detail-image');
    expect(modalImg).not.toBeNull();
    modalImg?.dispatchEvent(new Event('error'));
    fixture.detectChanges();

    expect(compiled.querySelector('img.product-detail-image')).toBeNull();
    expect(compiled.querySelector('.mock-modal')?.textContent).toContain(
      '::Catalog:NoImageAvailable',
    );
  });

  // 9. Dietary evaluation badges & modal alert
  it('should render dietary evaluation badges on cards and alert details in the modal', () => {
    const warningProduct: ExternalProductDto = {
      ...fullProduct,
      barcode: '7790000001001',
      dietaryEvaluation: {
        verificationStatus: DietaryVerificationStatus.Warning,
        matchedTerms: ['milk', 'lactose'],
        informationalMessage: 'Contains watched terms',
      },
    };
    const compatibleProduct: ExternalProductDto = {
      ...fullProduct,
      barcode: '7790000001002',
      dietaryEvaluation: {
        verificationStatus: DietaryVerificationStatus.Compatible,
        matchedTerms: [],
        informationalMessage: null,
      },
    };
    const notConfiguredProduct: ExternalProductDto = {
      ...fullProduct,
      barcode: '7790000001003',
      dietaryEvaluation: {
        verificationStatus: DietaryVerificationStatus.NotConfigured,
        matchedTerms: [],
        informationalMessage: null,
      },
    };

    component.selectMode('text');
    externalCatalogServiceMock.search.mockReturnValueOnce(
      of<ExternalProductSearchResultDto>({
        status: ExternalProductQueryStatus.Found,
        results: {
          items: [warningProduct, compatibleProduct, notConfiguredProduct],
          totalCount: 3,
        },
      }),
    );

    component.textForm.controls.query.setValue('milk');
    component.searchByText();
    fixture.detectChanges();

    const cards = (fixture.nativeElement as HTMLElement).querySelectorAll(
      'article.catalog-product-card',
    );
    expect(cards.length).toBe(3);
    expect(cards[0].textContent).toContain('::Catalog:DietaryStatus:Warning');
    expect(cards[1].textContent).toContain('::Catalog:DietaryStatus:Compatible');
    expect(cards[2].textContent).not.toContain('::Catalog:DietaryStatus:NotConfigured');

    component.openDetail(warningProduct);
    fixture.detectChanges();

    const modal = (fixture.nativeElement as HTMLElement).querySelector('.mock-modal');
    expect(modal?.querySelector('app-dietary-alert')).not.toBeNull();
    expect(modal?.textContent).toContain('::DietaryAlert:WarningTitle');
    expect(modal?.textContent).toContain('::DietaryAlert:WarningMessage');
    expect(modal?.textContent).toContain('milk');
    expect(modal?.textContent).toContain('lactose');
  });

  // 10. Save product to internal catalog (RF-08)
  it('should select an ItemCategory, call saveFromExternal, and mark the product with its returned internalProductId (RF-08)', () => {
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
      of<ExternalProductResultDto>({
        status: ExternalProductQueryStatus.Found,
        product: fullProduct,
      }),
    );

    const savedDto: ProductDto = {
      id: 'prod-guid-123',
      barcode: '7790895000997',
      name: 'Whole Milk',
      category: ItemCategory.Dairy,
    };
    productServiceMock.saveFromExternal.mockReturnValueOnce(of(savedDto));

    component.barcodeForm.controls.barcode.setValue('7790895000997');
    component.searchByBarcode();
    fixture.detectChanges();

    component.openDetail(fullProduct);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const categorySelect = compiled.querySelector<HTMLSelectElement>('#catalog-save-category');
    expect(categorySelect).not.toBeNull();
    const categoryOptionTexts = Array.from(categorySelect!.options).map(o => o.textContent?.trim());
    expect(categoryOptionTexts).toContain('::Enum:ItemCategory.13');

    // Index 0 is disabled placeholder (null); index 1 is ItemCategory.Dairy
    categorySelect!.value = categorySelect!.options[1].value;
    categorySelect!.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    const saveBtn = compiled.querySelector<HTMLButtonElement>('.mock-modal-footer button.btn-primary');
    expect(saveBtn).not.toBeNull();
    expect(saveBtn?.disabled).toBe(false);
    saveBtn?.click();
    fixture.detectChanges();

    expect(productServiceMock.saveFromExternal).toHaveBeenCalledWith(
      {
        barcode: '7790895000997',
        name: 'Whole Milk',
        category: ItemCategory.Dairy,
        brand: 'La Serenisima',
        quantity: '1 L',
        ingredients: 'Whole cow milk, vitamin A, vitamin D',
        allergens: 'Milk',
        externalCategories: 'Dairy, Milk',
        imageUrl: 'https://images.openfoodfacts.org/milk.jpg',
        nutriScore: 'B',
        novaGroup: 1,
      },
      { skipHandleError: true },
    );

    expect(component.selectedProduct()?.internalProductId).toBe('prod-guid-123');
    expect(component.products()[0].internalProductId).toBe('prod-guid-123');
    expect(component.saveSuccessMessage()).toBe('::Catalog:SavedSuccess');
    expect(compiled.querySelector('.mock-modal')?.textContent).toContain('::Catalog:SavedSuccess');
    expect(compiled.querySelector('.mock-modal')?.textContent).toContain('::Catalog:AlreadySaved');
    expect(compiled.querySelector('article.catalog-product-card')?.textContent).toContain(
      '::Catalog:AlreadySaved',
    );
  });

  // 11. Conditional manual name input when product.name is null
  it('should require a manual product name when product.name is null and update name + internalProductId after save', () => {
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
      of<ExternalProductResultDto>({
        status: ExternalProductQueryStatus.Found,
        product: incompleteProduct,
      }),
    );

    productServiceMock.saveFromExternal.mockReturnValueOnce(
      of<ProductDto>({
        id: 'prod-guid-999',
        barcode: '7790000000001',
        name: 'Homemade Granola',
        category: ItemCategory.DryGoods,
      }),
    );

    component.barcodeForm.controls.barcode.setValue('7790000000001');
    component.searchByBarcode();
    fixture.detectChanges();

    component.openDetail(incompleteProduct);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const nameInput = compiled.querySelector<HTMLInputElement>('#catalog-save-name');
    const categorySelect = compiled.querySelector<HTMLSelectElement>('#catalog-save-category');
    expect(nameInput).not.toBeNull();
    expect(categorySelect).not.toBeNull();

    // Selecting category without filling manual name keeps save button disabled
    const modalDebug = fixture.debugElement.query(By.directive(ProductDetailModalComponent));
    const modalInstance = modalDebug.componentInstance as ProductDetailModalComponent;
    modalInstance.saveForm.controls.category.setValue(ItemCategory.DryGoods);
    fixture.detectChanges();

    expect(modalInstance.saveForm.invalid).toBe(true);
    modalInstance.submitSave();
    expect(productServiceMock.saveFromExternal).not.toHaveBeenCalled();

    // Fill manual name and submit
    nameInput!.value = '  Homemade Granola  ';
    nameInput!.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    expect(modalInstance.saveForm.valid).toBe(true);
    modalInstance.submitSave();
    fixture.detectChanges();

    expect(productServiceMock.saveFromExternal).toHaveBeenCalledWith(
      expect.objectContaining({
        barcode: '7790000000001',
        name: 'Homemade Granola',
        category: ItemCategory.DryGoods,
      }),
      { skipHandleError: true },
    );

    expect(component.selectedProduct()?.name).toBe('Homemade Granola');
    expect(component.selectedProduct()?.internalProductId).toBe('prod-guid-999');
    expect(component.products()[0].name).toBe('Homemade Granola');
    expect(component.products()[0].internalProductId).toBe('prod-guid-999');
  });

  // 12. Save error handling and isSaving guards against double submit and modal close
  it('should guard against double submit and modal close while saving, and display SaveError on failure', () => {
    const saveSubject = new Subject<ProductDto>();
    productServiceMock.saveFromExternal.mockReturnValue(saveSubject.asObservable());

    component.openDetail(fullProduct);
    fixture.detectChanges();

    const dto = {
      barcode: '7790895000997',
      name: 'Whole Milk',
      category: ItemCategory.Dairy,
    };

    component.onSaveProduct(dto);
    expect(component.isSaving()).toBe(true);
    expect(productServiceMock.saveFromExternal).toHaveBeenCalledTimes(1);

    // Second save call while in-flight must be ignored
    component.onSaveProduct(dto);
    expect(productServiceMock.saveFromExternal).toHaveBeenCalledTimes(1);

    // Attempt to close modal while saving must be ignored
    component.onDetailModalVisibleChange(false);
    expect(component.isDetailModalOpen()).toBe(true);

    // Fail save request
    saveSubject.error(new Error('HTTP 500'));
    fixture.detectChanges();

    expect(component.isSaving()).toBe(false);
    expect(component.isDetailModalOpen()).toBe(true);
    expect(component.saveError()).toBe('::Catalog:SaveError');
    expect((fixture.nativeElement as HTMLElement).querySelector('.mock-modal')?.textContent).toContain(
      '::Catalog:SaveError',
    );

    // Once isSaving is false, closing the modal works and clears feedback signals
    component.onDetailModalVisibleChange(false);
    expect(component.isDetailModalOpen()).toBe(false);
    expect(component.saveError()).toBeNull();
  });

  // 13. Manual homemade product creation (without barcode) from header button
  it('should create a manual homemade product without barcode and show confirmation banner', () => {
    const createdHomemade: ProductDto = {
      id: 'manual-prod-1',
      barcode: 'MANUAL-A1B2C3D4E5F6',
      name: 'Pan casero de masa madre',
      category: ItemCategory.Bakery,
      brand: 'Casero',
      quantity: '750 g',
      ingredients: 'Harina, agua, sal',
      allergens: 'Gluten',
    };
    productServiceMock.createManual.mockReturnValue(of(createdHomemade));

    const el = fixture.nativeElement as HTMLElement;
    const openBtn = el.querySelector<HTMLButtonElement>('#catalog-manual-add-btn');
    expect(openBtn).not.toBeNull();
    openBtn!.click();
    fixture.detectChanges();

    expect(component.isManualModalOpen()).toBe(true);

    const modalDebug = fixture.debugElement.query(By.directive(ManualProductModalComponent));
    const modalInstance = modalDebug.componentInstance as ManualProductModalComponent;

    // Submit button disabled before required fields are filled
    const submitBtn = el.querySelector<HTMLButtonElement>('#manual-product-submit-btn');
    expect(submitBtn?.disabled).toBe(true);

    // Fill form without barcode (homemade)
    modalInstance.manualForm.setValue({
      name: '  Pan casero de masa madre  ',
      category: ItemCategory.Bakery,
      barcode: '   ',
      brand: '  Casero  ',
      quantity: ' 750 g ',
      ingredients: ' Harina, agua, sal ',
      allergens: ' Gluten ',
    });
    fixture.detectChanges();

    expect(submitBtn?.disabled).toBe(false);
    submitBtn!.click();
    fixture.detectChanges();

    expect(productServiceMock.createManual).toHaveBeenCalledWith(
      {
        barcode: null,
        name: 'Pan casero de masa madre',
        category: ItemCategory.Bakery,
        brand: 'Casero',
        quantity: '750 g',
        ingredients: 'Harina, agua, sal',
        allergens: 'Gluten',
      },
      { skipHandleError: true },
    );
    expect(component.isManualModalOpen()).toBe(false);
    expect(component.lastCreatedManualProduct()).toEqual(createdHomemade);
    expect(el.textContent).toContain(
      '::Catalog:ManualModal:SuccessBanner:Pan casero de masa madre|MANUAL-A1B2C3D4E5F6',
    );

    // Dismissing confirmation banner clears state
    component.dismissManualSuccess();
    fixture.detectChanges();
    expect(component.lastCreatedManualProduct()).toBeNull();
  });

  // 14. Opening manual modal from NotFound empty state pre-fills searched barcode and validates format
  it('should pre-fill searched barcode when opening manual modal from NotFound empty state', () => {
    externalCatalogServiceMock.getByBarcode.mockReturnValue(
      of<ExternalProductResultDto>({
        status: ExternalProductQueryStatus.NotFound,
        product: null,
      }),
    );

    component.barcodeForm.controls.barcode.setValue('7799990001122');
    component.searchByBarcode();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('empty');

    const el = fixture.nativeElement as HTMLElement;
    const emptyManualBtn = el.querySelector<HTMLButtonElement>('#catalog-empty-manual-add-btn');
    expect(emptyManualBtn).not.toBeNull();
    emptyManualBtn!.click();
    fixture.detectChanges();

    const modalDebug = fixture.debugElement.query(By.directive(ManualProductModalComponent));
    const modalInstance = modalDebug.componentInstance as ManualProductModalComponent;

    expect(component.isManualModalOpen()).toBe(true);
    expect(modalInstance.manualForm.controls.barcode.value).toBe('7799990001122');

    // Invalid non-numeric barcode fails client validation
    modalInstance.manualForm.controls.barcode.setValue('INVALID-CODE');
    modalInstance.manualForm.controls.barcode.markAsTouched();
    fixture.detectChanges();
    expect(modalInstance.manualForm.controls.barcode.hasError('barcodeFormat')).toBe(true);
  });

  // 15. Manual product save error (duplicate barcode & generic error) preserves form and prevents close while in-flight
  it('should handle duplicate barcode and generic errors without resetting manual form and block close while saving', () => {
    const manualSubject = new Subject<ProductDto>();
    productServiceMock.createManual.mockReturnValue(manualSubject.asObservable());

    component.openManualModal();
    fixture.detectChanges();

    const modalDebug = fixture.debugElement.query(By.directive(ManualProductModalComponent));
    const modalInstance = modalDebug.componentInstance as ManualProductModalComponent;
    modalInstance.manualForm.setValue({
      name: 'Alfajor artesanal',
      category: ItemCategory.Snacks,
      barcode: '7799990001133',
      brand: 'Local',
      quantity: '60 g',
      ingredients: '',
      allergens: '',
    });
    fixture.detectChanges();

    modalInstance.submit();
    expect(component.isSavingManual()).toBe(true);
    expect(productServiceMock.createManual).toHaveBeenCalledTimes(1);

    // Duplicate in-flight submit and close attempts are ignored
    modalInstance.submit();
    component.onManualModalVisibleChange(false);
    expect(productServiceMock.createManual).toHaveBeenCalledTimes(1);
    expect(component.isManualModalOpen()).toBe(true);

    // Duplicate barcode error preserves form values
    manualSubject.error({
      error: {
        error: {
          code: DUPLICATE_PRODUCT_BARCODE_ERROR_CODE,
        },
      },
    });
    fixture.detectChanges();

    expect(component.isSavingManual()).toBe(false);
    expect(component.isManualModalOpen()).toBe(true);
    expect(component.manualSaveError()).toBe('::Catalog:ManualModal:DuplicateBarcodeError');
    expect(modalInstance.manualForm.controls.name.value).toBe('Alfajor artesanal');
    expect(modalInstance.manualForm.controls.barcode.value).toBe('7799990001133');

    // Generic error fallback
    productServiceMock.createManual.mockReturnValue(throwError(() => new Error('HTTP 500')));
    modalInstance.submit();
    fixture.detectChanges();
    expect(component.manualSaveError()).toBe('::Catalog:ManualModal:SaveError');

    // Closing once idle clears error
    component.onManualModalVisibleChange(false);
    expect(component.isManualModalOpen()).toBe(false);
    expect(component.manualSaveError()).toBeNull();
  });

  it('should navigate to /pantry with addProductId query param when clicking Add to Pantry on a saved product', () => {
    const router = TestBed.inject(Router);
    const navigateSpy = vi.spyOn(router, 'navigate').mockResolvedValue(true);

    const savedProduct: ExternalProductDto = {
      barcode: '7790895000997',
      name: 'Galletitas Dulces',
      internalProductId: 'prod-saved-123',
      dietaryEvaluation: {
        verificationStatus: DietaryVerificationStatus.Compatible,
        matchedTerms: [],
      },
    };

    component.openDetail(savedProduct);
    fixture.detectChanges();

    const addBtn = fixture.nativeElement.querySelector(
      '#catalog-add-to-pantry-btn',
    ) as HTMLButtonElement | null;
    expect(addBtn).not.toBeNull();

    addBtn!.click();
    fixture.detectChanges();

    expect(component.isDetailModalOpen()).toBe(false);
    expect(navigateSpy).toHaveBeenCalledWith(['/pantry'], {
      queryParams: { addProductId: 'prod-saved-123' },
    });
  });

  it('should map HTTP 429 from local rate limiter to RateLimitExceeded in both barcode and text search', () => {
    externalCatalogServiceMock.getByBarcode.mockReturnValueOnce(
      throwError(() => ({ status: 429, statusText: 'Too Many Requests' })),
    );

    component.barcodeForm.controls.barcode.setValue('7790895000997');
    component.searchByBarcode();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(component.queryStatus()).toBe(ExternalProductQueryStatus.RateLimitExceeded);
    expect(component.errorMessageKey()).toBe('::Catalog:RateLimitExceeded');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain(
      '::Catalog:RateLimitExceeded',
    );

    component.selectMode('text');
    externalCatalogServiceMock.search.mockReturnValueOnce(
      throwError(() => ({ status: 429, statusText: 'Too Many Requests' })),
    );

    component.textForm.controls.query.setValue('milk');
    component.searchByText();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    expect(component.queryStatus()).toBe(ExternalProductQueryStatus.RateLimitExceeded);
    expect(component.errorMessageKey()).toBe('::Catalog:RateLimitExceeded');
    expect((fixture.nativeElement as HTMLElement).textContent).toContain(
      '::Catalog:RateLimitExceeded',
    );
  });
});

describe('catalog.helpers', () => {
  it('should validate required, barcode, minLength, and maxLength after trimming', () => {
    expect(trimmedRequiredValidator(new FormControl('   '))).toEqual({ required: true });
    expect(trimmedRequiredValidator(new FormControl('abc'))).toBeNull();

    expect(trimmedBarcodeValidator(new FormControl(''))).toBeNull();
    expect(trimmedBarcodeValidator(new FormControl(' 7790895000997 '))).toBeNull();
    expect(trimmedBarcodeValidator(new FormControl('1'.repeat(32)))).toBeNull();
    expect(trimmedBarcodeValidator(new FormControl('1'.repeat(33)))).toEqual({
      barcodeFormat: true,
    });
    expect(trimmedBarcodeValidator(new FormControl('7790-ABC'))).toEqual({ barcodeFormat: true });

    const minValidator = trimmedMinLengthValidator(MIN_SEARCH_QUERY_LENGTH);
    expect(minValidator(new FormControl('   '))).toBeNull();
    expect(minValidator(new FormControl(' a '))).toEqual({
      minlength: { requiredLength: MIN_SEARCH_QUERY_LENGTH, actualLength: 1 },
    });
    expect(minValidator(new FormControl(' ab '))).toBeNull();

    const maxValidator = trimmedMaxLengthValidator(MAX_SEARCH_QUERY_LENGTH);
    expect(maxValidator(new FormControl('   '))).toBeNull();
    expect(maxValidator(new FormControl('a'.repeat(MAX_SEARCH_QUERY_LENGTH)))).toBeNull();
    expect(maxValidator(new FormControl('a'.repeat(MAX_SEARCH_QUERY_LENGTH + 1)))).toEqual({
      maxlength: {
        requiredLength: MAX_SEARCH_QUERY_LENGTH,
        actualLength: MAX_SEARCH_QUERY_LENGTH + 1,
      },
    });
  });

  it('should normalize optional text, Nutri-Score, and NOVA group values safely', () => {
    expect(hasNonEmptyText('  hello  ')).toBe(true);
    expect(hasNonEmptyText('   ')).toBe(false);
    expect(hasNonEmptyText(null)).toBe(false);

    expect(normalizeOptionalText('  milk  ')).toBe('milk');
    expect(normalizeOptionalText('   ')).toBeNull();
    expect(normalizeOptionalText(undefined)).toBeNull();

    expect(getNormalizedNutriScore('a')).toBe('A');
    expect(getNormalizedNutriScore('  e  ')).toBe('E');
    expect(getNormalizedNutriScore('unknown')).toBeNull();
    expect(getNormalizedNutriScore('Z')).toBeNull();
    expect(getNutriScoreBadgeClass('c')).toBe('nutriscore-badge nutriscore-c');
    expect(getNutriScoreBadgeClass(null)).toBe('nutriscore-badge');

    expect(getValidNovaGroup(1)).toBe(1);
    expect(getValidNovaGroup(4)).toBe(4);
    expect(getValidNovaGroup(0)).toBeNull();
    expect(getValidNovaGroup(5)).toBeNull();
    expect(getValidNovaGroup(2.5)).toBeNull();
    expect(getValidNovaGroup(null)).toBeNull();
    expect(getNovaGroupBadgeClass(3)).toBe('nova-badge nova-3');
    expect(getNovaGroupBadgeClass(null)).toBe('nova-badge');
  });

  it('should map DietaryVerificationStatus to localization keys and CSS classes', () => {
    expect(getDietaryStatusLocalizationKey(DietaryVerificationStatus.Compatible)).toBe(
      '::Catalog:DietaryStatus:Compatible',
    );
    expect(getDietaryStatusLocalizationKey(DietaryVerificationStatus.Warning)).toBe(
      '::Catalog:DietaryStatus:Warning',
    );
    expect(getDietaryStatusLocalizationKey(DietaryVerificationStatus.Unverifiable)).toBe(
      '::Catalog:DietaryStatus:Unverifiable',
    );
    expect(getDietaryStatusLocalizationKey(DietaryVerificationStatus.NotConfigured)).toBe(
      '::Catalog:DietaryStatus:NotConfigured',
    );
    expect(getDietaryStatusLocalizationKey(undefined)).toBe(
      '::Catalog:DietaryStatus:NotConfigured',
    );

    expect(getDietaryAlertClass(DietaryVerificationStatus.Warning)).toBe('alert-warning');
    expect(getDietaryAlertClass(DietaryVerificationStatus.Unverifiable)).toBe('alert-secondary');
    expect(getDietaryAlertClass(DietaryVerificationStatus.Compatible)).toBe('alert-success');
    expect(getDietaryAlertClass(DietaryVerificationStatus.NotConfigured)).toBe(
      'alert-light border text-muted',
    );

    expect(getDietaryBadgeClass(DietaryVerificationStatus.Warning)).toBe('text-bg-warning');
    expect(getDietaryBadgeClass(DietaryVerificationStatus.Unverifiable)).toBe('text-bg-secondary');
    expect(getDietaryBadgeClass(DietaryVerificationStatus.Compatible)).toBe('text-bg-success');
    expect(getDietaryBadgeClass(DietaryVerificationStatus.NotConfigured)).toBe('text-bg-light');
  });

  it('should extract ABP error code safely from nested HTTP error payloads', () => {
    expect(
      extractAbpErrorCode({ error: { error: { code: DUPLICATE_PRODUCT_BARCODE_ERROR_CODE } } }),
    ).toBe(DUPLICATE_PRODUCT_BARCODE_ERROR_CODE);
    expect(extractAbpErrorCode({ error: { code: 'SmartPantry:Other' } })).toBe('SmartPantry:Other');
    expect(extractAbpErrorCode({ code: 'DirectCode' })).toBe('DirectCode');
    expect(extractAbpErrorCode(new Error('Network'))).toBeNull();
    expect(extractAbpErrorCode(null)).toBeNull();
  });
});
