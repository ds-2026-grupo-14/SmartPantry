import { Pipe, PipeTransform } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FormControl, FormGroup } from '@angular/forms';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import {
  LIST_QUERY_DEBOUNCE_TIME,
  LocalizationPipe,
  LocalizationService,
} from '@abp/ng.core';
import { Confirmation, ConfirmationService, ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import { Component, Directive, EventEmitter, Input, Output } from '@angular/core';
import {
  IntegrationMetricsComponent,
  dateRangeValidator,
} from './admin/integration-metrics/integration-metrics.component';
import {
  IntegrationMetricsService,
  IntegrationMetricsSummaryDto,
} from './proxy/integration-metrics';
import {
  BARCODE_PATTERN,
  extractAbpErrorCode,
  getNormalizedNutriScore,
  getValidNovaGroup,
  trimmedBarcodeValidator,
  trimmedMaxLengthValidator,
  trimmedMinLengthValidator,
  trimmedRequiredValidator,
} from './catalog/catalog.helpers';
import {
  MAX_QUANTITY,
  PantryComponent,
  calendarDateValidator,
  customUnitGroupValidator,
} from './pantry/pantry.component';
import { ProductDetailModalComponent } from './catalog/product-detail-modal/product-detail-modal.component';
import { ExternalProductDto } from './proxy/external-product-catalog';
import { PantryItemState, PantryService } from './proxy/pantry';
import { ProductService } from './proxy/products';
import {
  PreferencesComponent,
  normalizeDietaryTerm,
} from './preferences/preferences.component';
import { DietaryPreferenceService } from './proxy/preferences';

const ES_TEXTS: Record<string, string> = {
  '::Pantry:Title': 'Mi despensa',
  '::Pantry:Unit:Kg': 'Kg',
  '::Pantry:Unit:Units': 'unidades',
  '::Pantry:Warning:ExpiredOn': 'Vencido el {0}',
  '::Pantry:Warning:ExpiringSoonOn': 'Próximo a vencer el {0}',
  '::Pantry:Warning:DietaryMatch': 'Advertencia informativa: coincidencia detectada con sus preferencias: {0}',
  '::Pantry:Warning:DietaryUnverifiable': 'No verificable: faltan datos de ingredientes o alérgenos para contrastar con sus preferencias.',
  '::Preferences:Title': 'Preferencias alimentarias y alertas',
  '::Metrics:Title': 'Métricas de integración externa',
  '::Metrics:Operation:BarcodeLookup': 'Búsqueda por código de barras',
  '::Metrics:Operation:TextSearch': 'Búsqueda por texto',
};

const EN_TEXTS: Record<string, string> = {
  '::Pantry:Title': 'My pantry',
  '::Pantry:Unit:Kg': 'Kg',
  '::Pantry:Unit:Units': 'units',
  '::Pantry:Warning:ExpiredOn': 'Expired on {0}',
  '::Pantry:Warning:ExpiringSoonOn': 'Expiring soon on {0}',
  '::Pantry:Warning:DietaryMatch': 'Informational warning: match detected with your preferences: {0}',
  '::Pantry:Warning:DietaryUnverifiable': 'Unverifiable: missing ingredient or allergen data to evaluate against your preferences.',
  '::Preferences:Title': 'Dietary preferences & alerts',
  '::Metrics:Title': 'External integration metrics',
  '::Metrics:Operation:BarcodeLookup': 'Barcode lookup',
  '::Metrics:Operation:TextSearch': 'Text search',
};

let activeDictionary: Record<string, string> = ES_TEXTS;

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class DictionaryLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined, ...params: unknown[]): string {
    if (!key) {
      return '';
    }
    let template = activeDictionary[key] ?? key;
    params.forEach((param, idx) => {
      template = template.replace(`{${idx}}`, String(param ?? ''));
    });
    return template;
  }
}

@Component({
  selector: 'abp-modal',
  standalone: true,
  template: '',
})
class StubModalComponent {
  @Input() visible = false;
  @Input() busy = false;
  @Input() options?: unknown;
  @Input() suppressUnsavedChangesWarning = false;
  @Output() visibleChange = new EventEmitter<boolean>();
}

@Directive({
  selector: '[abpClose]',
  standalone: true,
})
class StubModalCloseDirective {}

describe('Aggressive IDM, Unicode, Security, and Multi-Language Invariance (es vs en)', () => {
  it('normalizeDietaryTerm should match C# DietaryTermNormalizer across Unicode combining marks, accents, and semicolon injection', () => {
    expect(normalizeDietaryTerm('  Maní;  Tostado\t')).toBe('mani tostado');
    expect(normalizeDietaryTerm('GLUTEN')).toBe('gluten');
    expect(normalizeDietaryTerm('İSTANBUL')).toBe('istanbul');
    expect(normalizeDietaryTerm(';;;')).toBe('');
    // Extended Unicode NonSpacingMark (\p{Mn}): Greek combining tonos + Hebrew/Arabic combining marks
    expect(normalizeDietaryTerm('α\u0301λφα')).toBe('αλφα');
    expect(normalizeDietaryTerm('e\u0301\u0327')).toBe('e');
    expect(normalizeDietaryTerm('café   con    leche')).toBe('cafe con leche');
  });

  it('calendarDateValidator, customUnitGroupValidator, and dateRangeValidator should enforce exact boundaries and reject impossible dates', () => {
    // Leap years and calendar bounds
    expect(calendarDateValidator(new FormControl('1900-01-01'))).toBeNull();
    expect(calendarDateValidator(new FormControl('2024-02-29'))).toBeNull();
    expect(calendarDateValidator(new FormControl('2100-12-31'))).toBeNull();
    expect(calendarDateValidator(new FormControl('1899-12-31'))).toEqual({ invalidDate: true });
    expect(calendarDateValidator(new FormControl('2101-01-01'))).toEqual({ invalidDate: true });
    expect(calendarDateValidator(new FormControl('2025-02-29'))).toEqual({ invalidDate: true });
    expect(calendarDateValidator(new FormControl('2026-02-30'))).toEqual({ invalidDate: true });
    expect(calendarDateValidator(new FormControl('2026-04-31'))).toEqual({ invalidDate: true });
    expect(calendarDateValidator(new FormControl('not-a-date'))).toEqual({ invalidDate: true });

    // Custom unit validator
    const invalidCustomUnit = new FormGroup({
      unitSelection: new FormControl('__OTHER__'),
      unit: new FormControl('   '),
    });
    expect(customUnitGroupValidator(invalidCustomUnit)).toEqual({ customUnitRequired: true });

    const validCustomUnit = new FormGroup({
      unitSelection: new FormControl('__OTHER__'),
      unit: new FormControl('frascos'),
    });
    expect(customUnitGroupValidator(validCustomUnit)).toBeNull();

    // IntegrationMetrics dateRangeValidator rejects non-real dates & inverted ranges (Fix P2-5)
    expect(
      dateRangeValidator(new FormGroup({ fromDate: new FormControl('2026-11-01'), toDate: new FormControl('2026-11-01') })),
    ).toBeNull();
    expect(
      dateRangeValidator(new FormGroup({ fromDate: new FormControl('2026-11-05'), toDate: new FormControl('2026-11-01') })),
    ).toEqual({ invalidDateRange: true });
    expect(
      dateRangeValidator(new FormGroup({ fromDate: new FormControl('2026-02-30'), toDate: new FormControl('2026-03-05') })),
    ).toEqual({ invalidDateRange: true });
    expect(
      dateRangeValidator(new FormGroup({ fromDate: new FormControl('2026-02-01'), toDate: new FormControl('invalid') })),
    ).toEqual({ invalidDateRange: true });
  });

  it('catalog helpers should validate exact boundaries and parse hostile inputs safely', () => {
    expect(BARCODE_PATTERN.test('1')).toBe(true);
    expect(BARCODE_PATTERN.test('9'.repeat(32))).toBe(true);
    expect(BARCODE_PATTERN.test('9'.repeat(33))).toBe(false);
    expect(BARCODE_PATTERN.test('779089500099A')).toBe(false);

    expect(trimmedRequiredValidator(new FormControl('   '))).toEqual({ required: true });
    expect(trimmedBarcodeValidator(new FormControl('  7790895000997  '))).toBeNull();
    expect(trimmedBarcodeValidator(new FormControl('abc'))).toEqual({ barcodeFormat: true });
    expect(trimmedMinLengthValidator(2)(new FormControl(' a '))).toEqual({
      minlength: { requiredLength: 2, actualLength: 1 },
    });
    expect(trimmedMaxLengthValidator(100)(new FormControl('x'.repeat(101)))).toEqual({
      maxlength: { requiredLength: 100, actualLength: 101 },
    });

    expect(getNormalizedNutriScore(' c ')).toBe('C');
    expect(getNormalizedNutriScore('unknown')).toBeNull();
    expect(getValidNovaGroup(1)).toBe(1);
    expect(getValidNovaGroup(4)).toBe(4);
    expect(getValidNovaGroup(0)).toBeNull();
    expect(getValidNovaGroup(5)).toBeNull();
    expect(getValidNovaGroup(2.5)).toBeNull();

    expect(extractAbpErrorCode({ error: { error: { code: 'SmartPantry:Product:DuplicateBarcode' } } })).toBe(
      'SmartPantry:Product:DuplicateBarcode',
    );
    expect(extractAbpErrorCode({ error: { code: 'DirectCode' } })).toBe('DirectCode');
    expect(extractAbpErrorCode(null)).toBeNull();
  });

  it('PantryComponent should execute identical business logic, XSS escaping, and reactive warning translation across es and en', async () => {
    const xssNote = '<img src=x onerror=alert(1)>';
    const outcomes: Record<string, {
      status: string;
      expiredRendered: string;
      dietaryRendered: string;
      unverifiableRendered: string;
      xssInjectedImgCount: number;
      createValidWithZeroQty: boolean;
      createValidWithMinQty: boolean;
      createValidWithOverMaxNotes: boolean;
    }> = {};

    for (const [locale, dict] of [
      ['es', ES_TEXTS],
      ['en', EN_TEXTS],
    ] as const) {
      activeDictionary = dict;
      const listSubject = new Subject<{ items: unknown[]; totalCount: number }>();
      const pantryServiceMock = {
        getList: vi.fn(() => listSubject.asObservable()),
        create: vi.fn(() => of({})),
        update: vi.fn(() => of({})),
        consume: vi.fn(() => of({})),
        delete: vi.fn(() => of(void 0)),
      };
      const productServiceMock = {
        getList: vi.fn(() => of({ items: [{ id: 'p-1', name: 'Leche' }], totalCount: 1 })),
      };
      const localizationMock = {
        instant: vi.fn((key: string) => dict[key] ?? key),
      };

      TestBed.resetTestingModule();
      await TestBed.configureTestingModule({
        imports: [PantryComponent],
        providers: [
          { provide: LIST_QUERY_DEBOUNCE_TIME, useValue: 0 },
          { provide: PantryService, useValue: pantryServiceMock },
          { provide: ProductService, useValue: productServiceMock },
          { provide: ConfirmationService, useValue: { warn: vi.fn() } },
          { provide: LocalizationService, useValue: localizationMock },
          { provide: ActivatedRoute, useValue: { queryParamMap: new BehaviorSubject(convertToParamMap({})) } },
          { provide: Router, useValue: { navigate: vi.fn(() => Promise.resolve(true)) } },
        ],
      })
        .overrideComponent(PantryComponent, {
          remove: { imports: [LocalizationPipe, ModalComponent, ModalCloseDirective] },
          add: { imports: [DictionaryLocalizationPipe, StubModalComponent, StubModalCloseDirective] },
        })
        .compileComponents();

      const fixture = TestBed.createComponent(PantryComponent);
      const component = fixture.componentInstance;
      fixture.detectChanges();

      listSubject.next({
        items: [
          {
            id: 'item-1',
            productName: 'Galletitas',
            state: PantryItemState.Active,
            quantity: 2,
            unit: 'Kg',
            expirationDate: '2026-11-01T00:00:00',
            isExpired: true,
            privateNotes: xssNote,
            activeWarnings: [
              { id: 'w-1', warningType: 'Expiration', message: 'Vencido el 01/11/2026' },
              {
                id: 'w-2',
                warningType: 'DietaryPreference',
                message: 'Advertencia informativa: coincidencia detectada con sus preferencias: gluten',
              },
              {
                id: 'w-3',
                warningType: 'DietaryPreference',
                message: 'No verificable: faltan datos de ingredientes o alérgenos para contrastar con sus preferencias.',
              },
            ],
          },
        ],
        totalCount: 1,
      });
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      const warningItems = Array.from(el.querySelectorAll('.pantry-table .pantry-warnings li')).map(li =>
        li.textContent?.trim() ?? '',
      );

      // Verify identical form boundary behavior in both languages
      component.openCreateModal();
      const form = component.createForm();
      form.get('productId')?.setValue('p-1');
      form.get('quantity')?.setValue(0);
      const createValidWithZeroQty = form.valid;
      form.get('quantity')?.setValue(0.01);
      const createValidWithMinQty = form.valid;
      form.get('privateNotes')?.setValue('x'.repeat(501));
      const createValidWithOverMaxNotes = form.valid;

      outcomes[locale] = {
        status: component.viewStatus(),
        expiredRendered: warningItems[0] ?? '',
        dietaryRendered: warningItems[1] ?? '',
        unverifiableRendered: warningItems[2] ?? '',
        xssInjectedImgCount: el.querySelectorAll('img').length,
        createValidWithZeroQty,
        createValidWithMinQty,
        createValidWithOverMaxNotes,
      };
    }

    // Identical state & validation rules across es and en
    expect(outcomes['es'].status).toBe('results');
    expect(outcomes['en'].status).toBe('results');
    expect(outcomes['es'].xssInjectedImgCount).toBe(0);
    expect(outcomes['en'].xssInjectedImgCount).toBe(0);
    expect(outcomes['es'].createValidWithZeroQty).toBe(false);
    expect(outcomes['en'].createValidWithZeroQty).toBe(false);
    expect(outcomes['es'].createValidWithMinQty).toBe(true);
    expect(outcomes['en'].createValidWithMinQty).toBe(true);
    expect(outcomes['es'].createValidWithOverMaxNotes).toBe(false);
    expect(outcomes['en'].createValidWithOverMaxNotes).toBe(false);

    // Localized display texts strictly match active locale
    expect(outcomes['es'].expiredRendered).toBe('Vencido el 01/11/2026');
    expect(outcomes['en'].expiredRendered).toBe('Expired on 01/11/2026');
    expect(outcomes['es'].dietaryRendered).toContain('Advertencia informativa');
    expect(outcomes['en'].dietaryRendered).toContain('Informational warning');
    expect(outcomes['es'].unverifiableRendered).toContain('No verificable');
    expect(outcomes['en'].unverifiableRendered).toContain('Unverifiable');
  }, 15_000);

  it('PreferencesComponent should produce identical normalized terms and validation rejections across es and en', async () => {
    const snapshots: Record<string, { terms: string[]; dupRejected: boolean; shortRejected: boolean; payload: unknown }> = {};

    for (const [locale, dict] of [
      ['es', ES_TEXTS],
      ['en', EN_TEXTS],
    ] as const) {
      activeDictionary = dict;
      let lastSavedPayload: unknown = null;
      const prefServiceMock = {
        getMyPreferences: vi.fn(() => of({ userId: 'u-1', watchedTerms: [], showAlertsOnScreen: true })),
        updateMyPreferences: vi.fn((dto: unknown) => {
          lastSavedPayload = dto;
          return of({ userId: 'u-1', ...(dto as object) });
        }),
      };

      TestBed.resetTestingModule();
      await TestBed.configureTestingModule({
        imports: [PreferencesComponent],
        providers: [{ provide: DietaryPreferenceService, useValue: prefServiceMock }],
      })
        .overrideComponent(PreferencesComponent, {
          remove: { imports: [LocalizationPipe] },
          add: { imports: [DictionaryLocalizationPipe] },
        })
        .compileComponents();

      const fixture = TestBed.createComponent(PreferencesComponent);
      const component = fixture.componentInstance;
      fixture.detectChanges();

      component.termControl.setValue('a');
      const shortRejected = !component.addTerm();

      component.termControl.setValue('  Maní;  ');
      expect(component.addTerm()).toBe(true);

      component.termControl.setValue('MANI');
      const dupRejected = !component.addTerm();

      snapshots[locale] = {
        terms: [...component.watchedTerms()],
        dupRejected,
        shortRejected,
        payload: lastSavedPayload,
      };
    }

    expect(snapshots['es']).toEqual(snapshots['en']);
    expect(snapshots['es'].terms).toEqual(['mani']);
    expect(snapshots['es'].shortRejected).toBe(true);
    expect(snapshots['es'].dupRejected).toBe(true);
  });

  it('IntegrationMetricsComponent should reject malformed calendar dates without throwing RangeError across es and en', async () => {
    for (const [, dict] of [
      ['es', ES_TEXTS],
      ['en', EN_TEXTS],
    ] as const) {
      activeDictionary = dict;
      const summary: IntegrationMetricsSummaryDto = {
        totalCalls: 10,
        successfulCalls: 9,
        notFoundCalls: 1,
        rateLimitedCalls: 0,
        serviceUnavailableCalls: 1,
        averageDurationMs: 250,
        maxDurationMs: 800,
        byOperation: [
          { operationType: 'BarcodeLookup', totalCalls: 6, errorRatePercent: 0, averageDurationMs: 200 },
          { operationType: 'TextSearch', totalCalls: 4, errorRatePercent: 25, averageDurationMs: 325 },
        ],
      };
      const metricsServiceMock = {
        getSummary: vi.fn(() => of(summary)),
      };

      TestBed.resetTestingModule();
      await TestBed.configureTestingModule({
        imports: [IntegrationMetricsComponent],
        providers: [{ provide: IntegrationMetricsService, useValue: metricsServiceMock }],
      })
        .overrideComponent(IntegrationMetricsComponent, {
          remove: { imports: [LocalizationPipe] },
          add: { imports: [DictionaryLocalizationPipe] },
        })
        .compileComponents();

      const fixture = TestBed.createComponent(IntegrationMetricsComponent);
      const component = fixture.componentInstance;
      fixture.detectChanges();

      metricsServiceMock.getSummary.mockClear();

      // Hostile impossible date must NOT throw RangeError and must NOT call API
      component.filterForm.setValue({ fromDate: '2026-02-30', toDate: '2026-03-05' });
      expect(component.filterForm.invalid).toBe(true);
      expect(() => component.applyCustomRange()).not.toThrow();
      expect(metricsServiceMock.getSummary).not.toHaveBeenCalled();

      // errorRateBadgeClass exact boundaries
      expect(component.errorRateBadgeClass(0)).toBe('bg-success');
      expect(component.errorRateBadgeClass(10)).toBe('bg-warning text-dark');
      expect(component.errorRateBadgeClass(10.1)).toBe('bg-danger');
      expect(component.operationLabelKey('BarcodeLookup')).toBe('::Metrics:Operation:BarcodeLookup');
      expect(component.operationLabelKey('TextSearch')).toBe('::Metrics:Operation:TextSearch');
      expect(component.operationLabelKey('CustomOp')).toBe('CustomOp');
    }
  });

  it('Catalog validators and Preferences save guards should handle null/empty inputs and blocked states cleanly', async () => {
    // Null/undefined branches across catalog helpers
    expect(trimmedRequiredValidator(new FormControl(null))).toEqual({ required: true });
    expect(trimmedBarcodeValidator(new FormControl(null))).toBeNull();
    expect(trimmedMinLengthValidator(2)(new FormControl(null))).toBeNull();
    expect(trimmedMaxLengthValidator(10)(new FormControl(null))).toBeNull();
    expect(extractAbpErrorCode({ error: { code: 400 } })).toBeNull();
    expect(extractAbpErrorCode({ code: 400 })).toBeNull();

    // PreferencesComponent auto-save early-return guards when loading or pending term is invalid
    const pendingSubject = new Subject<{ watchedTerms: string[]; showAlertsOnScreen: boolean }>();
    const prefServiceMock = {
      getMyPreferences: vi.fn(() => pendingSubject.asObservable()),
      updateMyPreferences: vi.fn(() => of({ watchedTerms: [], showAlertsOnScreen: true })),
    };

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [PreferencesComponent],
      providers: [{ provide: DietaryPreferenceService, useValue: prefServiceMock }],
    })
      .overrideComponent(PreferencesComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [DictionaryLocalizationPipe] },
      })
      .compileComponents();

    const fixture = TestBed.createComponent(PreferencesComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();

    // While loading, addTerm() and setShowAlertsOnScreen() must not call updateMyPreferences
    expect(component.viewStatus()).toBe('loading');
    component.termControl.setValue('gluten');
    expect(component.addTerm()).toBe(false);
    component.setShowAlertsOnScreen(false);
    expect(prefServiceMock.updateMyPreferences).not.toHaveBeenCalled();

    // Once loaded, invalid 1-char term must abort and not call API
    pendingSubject.next({ watchedTerms: ['gluten'], showAlertsOnScreen: true });
    pendingSubject.complete();
    fixture.detectChanges();

    component.termControl.setValue('x');
    expect(component.addTerm()).toBe(false);
    expect(prefServiceMock.updateMyPreferences).not.toHaveBeenCalled();
    expect(component.clientValidationError()).not.toBeNull();
  });

  it('Audit regressions: PantryComponent MAX_QUANTITY, busy modal locks, and delete double-submit/error recovery', async () => {
    const deleteSubject = new Subject<void>();
    const pantryServiceMock = {
      getList: vi.fn(() =>
        of({
          items: [
            {
              id: 'item-audit-1',
              productId: 'prod-1',
              productName: 'Aceite',
              quantity: 1,
              unit: 'l',
              state: PantryItemState.Active,
            },
          ],
          totalCount: 1,
        }),
      ),
      create: vi.fn(),
      update: vi.fn(),
      consume: vi.fn(),
      delete: vi.fn(() => deleteSubject.asObservable()),
    };
    const confirmationMock = {
      warn: vi.fn(() => of(Confirmation.Status.confirm)),
    };

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [PantryComponent],
      providers: [
        { provide: LIST_QUERY_DEBOUNCE_TIME, useValue: 0 },
        { provide: PantryService, useValue: pantryServiceMock },
        {
          provide: ProductService,
          useValue: { getList: vi.fn(() => of({ items: [], totalCount: 0 })) },
        },
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: new BehaviorSubject(convertToParamMap({})).asObservable(),
            snapshot: { queryParamMap: convertToParamMap({}) },
          },
        },
        { provide: Router, useValue: { navigate: vi.fn().mockResolvedValue(true) } },
        { provide: ConfirmationService, useValue: confirmationMock },
        { provide: LocalizationService, useValue: { instant: vi.fn((k: string) => k) } },
      ],
    })
      .overrideComponent(PantryComponent, {
        remove: { imports: [LocalizationPipe, ModalComponent, ModalCloseDirective] },
        add: { imports: [DictionaryLocalizationPipe, StubModalComponent, StubModalCloseDirective] },
      })
      .compileComponents();

    const fixture = TestBed.createComponent(PantryComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();

    // 1. MAX_QUANTITY enforced in both Create and Edit forms
    component.openCreateModal();
    component.createForm().patchValue({ quantity: MAX_QUANTITY });
    expect(component.createForm().get('quantity')?.hasError('max')).toBe(false);
    component.createForm().patchValue({ quantity: MAX_QUANTITY + 0.01 });
    expect(component.createForm().get('quantity')?.hasError('max')).toBe(true);

    const item = component.pantryItems()[0];
    component.edit(item);
    component.form().patchValue({ quantity: MAX_QUANTITY });
    expect(component.form().get('quantity')?.hasError('max')).toBe(false);
    component.form().patchValue({ quantity: 1_000_000_000_000 });
    expect(component.form().get('quantity')?.hasError('max')).toBe(true);

    // 2. Modal close blocked while saving/consuming/creating, allowed once idle
    component.isCreating.set(true);
    component.onCreateModalVisibleChange(false);
    expect(component.isCreateModalOpen()).toBe(true);
    component.isCreating.set(false);
    component.onCreateModalVisibleChange(false);
    expect(component.isCreateModalOpen()).toBe(false);

    component.isSaving.set(true);
    component.onEditModalVisibleChange(false);
    expect(component.isModalOpen()).toBe(true);
    component.isSaving.set(false);
    component.serverError.set('::Pantry:SaveError');
    component.onEditModalVisibleChange(false);
    expect(component.isModalOpen()).toBe(false);
    expect(component.serverError()).toBeNull();

    component.openConsumeModal(item);
    component.isConsuming.set(true);
    component.onConsumeModalVisibleChange(false);
    expect(component.isConsumeModalOpen()).toBe(true);
    component.isConsuming.set(false);
    component.consumeServerError.set('::Pantry:SaveError');
    component.onConsumeModalVisibleChange(false);
    expect(component.isConsumeModalOpen()).toBe(false);
    expect(component.consumeServerError()).toBeNull();

    // 3. Delete blocks concurrent double-submit and sets deleteError cleanly on failure
    component.delete(item);
    expect(component.isDeleting()).toBe(true);
    expect(pantryServiceMock.delete).toHaveBeenCalledTimes(1);

    component.delete(item); // Must be ignored while in flight
    expect(pantryServiceMock.delete).toHaveBeenCalledTimes(1);

    deleteSubject.error(new Error('500 Server Error'));
    expect(component.isDeleting()).toBe(false);
    expect(component.deleteError()).toBe('::Pantry:DeleteError');

    // Retry after failure works cleanly
    pantryServiceMock.delete.mockReturnValueOnce(throwError(() => new Error('Still failing')));
    component.delete(item);
    expect(pantryServiceMock.delete).toHaveBeenCalledTimes(2);
    expect(component.isDeleting()).toBe(false);
  });

  it('Audit regressions: PreferencesComponent blocks mutations while saving and cancels stale overlapping loads', async () => {
    const firstLoad$ = new Subject<{ watchedTerms: string[]; showAlertsOnScreen: boolean }>();
    const secondLoad$ = new Subject<{ watchedTerms: string[]; showAlertsOnScreen: boolean }>();
    const save$ = new Subject<{ watchedTerms: string[]; showAlertsOnScreen: boolean }>();
    const prefServiceMock = {
      getMyPreferences: vi
        .fn()
        .mockReturnValueOnce(firstLoad$.asObservable())
        .mockReturnValueOnce(secondLoad$.asObservable()),
      updateMyPreferences: vi.fn(() => save$.asObservable()),
    };

    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [PreferencesComponent],
      providers: [{ provide: DietaryPreferenceService, useValue: prefServiceMock }],
    })
      .overrideComponent(PreferencesComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [DictionaryLocalizationPipe] },
      })
      .compileComponents();

    const fixture = TestBed.createComponent(PreferencesComponent);
    const component = fixture.componentInstance;
    fixture.detectChanges();

    // Overlapping second load must cancel stale first load via switchMap
    component.loadPreferences();
    secondLoad$.next({ watchedTerms: ['soja'], showAlertsOnScreen: true });
    secondLoad$.complete();
    firstLoad$.next({ watchedTerms: ['stale-term'], showAlertsOnScreen: false });
    firstLoad$.complete();
    expect(component.watchedTerms()).toEqual(['soja']);
    expect(component.showAlertsOnScreen()).toBe(true);

    // While saving (triggered by setShowAlertsOnScreen), addTerm(), removeTerm(), and setShowAlertsOnScreen() must be blocked
    component.setShowAlertsOnScreen(false);
    expect(component.isSaving()).toBe(true);

    component.termControl.setValue('mani');
    expect(component.addTerm()).toBe(false);
    expect(component.watchedTerms()).toEqual(['soja']);

    component.removeTerm('soja');
    expect(component.watchedTerms()).toEqual(['soja']);

    component.setShowAlertsOnScreen(true);
    expect(component.showAlertsOnScreen()).toBe(false);

    save$.next({ watchedTerms: ['soja'], showAlertsOnScreen: false });
    save$.complete();
    expect(component.isSaving()).toBe(false);
  });

  it('Audit regressions: IntegrationMetrics dateRangeValidator enforces 1900..2100 bounds and ProductDetailModal preserves broken image state across same-URL updates', async () => {
    const outOfRangeLow = new FormGroup({
      fromDate: new FormControl('0001-01-01'),
      toDate: new FormControl('2026-01-01'),
    });
    expect(dateRangeValidator(outOfRangeLow)).toEqual({ invalidDateRange: true });

    const outOfRangeHigh = new FormGroup({
      fromDate: new FormControl('2026-01-01'),
      toDate: new FormControl('9999-12-31'),
    });
    expect(dateRangeValidator(outOfRangeHigh)).toEqual({ invalidDateRange: true });

    const validBounds = new FormGroup({
      fromDate: new FormControl('1900-01-01'),
      toDate: new FormControl('2100-12-31'),
    });
    expect(dateRangeValidator(validBounds)).toBeNull();

    // ProductDetailModal preserves imageLoadFailed when saved product keeps the same imageUrl
    TestBed.resetTestingModule();
    await TestBed.configureTestingModule({
      imports: [ProductDetailModalComponent],
    })
      .overrideComponent(ProductDetailModalComponent, {
        remove: { imports: [LocalizationPipe, ModalComponent, ModalCloseDirective] },
        add: { imports: [DictionaryLocalizationPipe, StubModalComponent, StubModalCloseDirective] },
      })
      .compileComponents();

    const modalFixture = TestBed.createComponent(ProductDetailModalComponent);
    const modal = modalFixture.componentInstance;
    const baseProduct: ExternalProductDto = {
      barcode: '7791234567890',
      name: 'Yogur',
      imageUrl: 'https://images.example.test/broken.jpg',
    };

    modalFixture.componentRef.setInput('product', baseProduct);
    modalFixture.componentRef.setInput('visible', true);
    modalFixture.detectChanges();

    modal.onImageError();
    expect(modal.imageLoadFailed()).toBe(true);

    // Same imageUrl after save (new object reference with internalProductId) -> must NOT flicker/reset
    modalFixture.componentRef.setInput('product', {
      ...baseProduct,
      internalProductId: 'saved-id-1',
    });
    modalFixture.detectChanges();
    expect(modal.imageLoadFailed()).toBe(true);

    // Different imageUrl -> MUST reset imageLoadFailed
    modalFixture.componentRef.setInput('product', {
      ...baseProduct,
      imageUrl: 'https://images.example.test/other.jpg',
    });
    modalFixture.detectChanges();
    expect(modal.imageLoadFailed()).toBe(false);
  });
});
