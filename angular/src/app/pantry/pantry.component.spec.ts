import { ComponentFixture, TestBed } from '@angular/core/testing';
import { NgTemplateOutlet } from '@angular/common';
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
import { FormControl } from '@angular/forms';
import { ActivatedRoute, ParamMap, Router, convertToParamMap } from '@angular/router';
import { BehaviorSubject, Subject, of, throwError } from 'rxjs';
import { Confirmation, ConfirmationService, ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import {
  LIST_QUERY_DEBOUNCE_TIME,
  LocalizationPipe,
  LocalizationService,
  PagedResultDto,
} from '@abp/ng.core';
import { PantryComponent, calendarDateValidator } from './pantry.component';
import { PantryItemDto, PantryItemState, PantryService } from '../proxy/pantry';
import { ItemCategory, ProductDto, ProductService } from '../proxy/products';
import { MedicalDisclaimerComponent } from '../shared/components/medical-disclaimer/medical-disclaimer.component';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined, ...params: unknown[]): string {
    const base = key ?? '';
    return params.length > 0 ? `${base}:${params.join(',')}` : base;
  }
}

@Component({
  selector: 'abp-modal',
  standalone: true,
  imports: [NgTemplateOutlet],
  template: `
    @if (visible) {
      <div class="mock-modal">
        <ng-container *ngTemplateOutlet="headerTpl ?? null" />
        <ng-container *ngTemplateOutlet="bodyTpl ?? null" />
        <ng-container *ngTemplateOutlet="footerTpl ?? null" />
      </div>
    }
  `,
})
class MockModalComponent {
  @Input() visible = false;
  @Input() busy = false;
  @Output() visibleChange = new EventEmitter<boolean>();
  @ContentChild('abpHeader', { read: TemplateRef }) headerTpl?: TemplateRef<unknown>;
  @ContentChild('abpBody', { read: TemplateRef }) bodyTpl?: TemplateRef<unknown>;
  @ContentChild('abpFooter', { read: TemplateRef }) footerTpl?: TemplateRef<unknown>;
}

@Directive({
  selector: '[abpClose]',
  standalone: true,
})
class MockModalCloseDirective {}

describe('PantryComponent (Capa 7)', () => {
  let fixture: ComponentFixture<PantryComponent>;
  let component: PantryComponent;
  let pantryServiceMock: {
    getList: ReturnType<typeof vi.fn>;
    create: ReturnType<typeof vi.fn>;
    update: ReturnType<typeof vi.fn>;
    consume: ReturnType<typeof vi.fn>;
    delete: ReturnType<typeof vi.fn>;
  };
  let productServiceMock: {
    getList: ReturnType<typeof vi.fn>;
  };
  let routerMock: {
    navigate: ReturnType<typeof vi.fn>;
  };
  let confirmationServiceMock: {
    warn: ReturnType<typeof vi.fn>;
  };
  let localizationServiceMock: {
    instant: ReturnType<typeof vi.fn>;
  };

  const defaultLocalizedUnits: Record<string, string> = {
    '::Pantry:Unit:Kg': 'Kg',
    '::Pantry:Unit:G': 'g',
    '::Pantry:Unit:L': 'l',
    '::Pantry:Unit:Ml': 'ml',
    '::Pantry:Unit:Units': 'unidades',
  };

  let getListSubject: Subject<PagedResultDto<PantryItemDto>>;
  let queryParamMapSubject: BehaviorSubject<ParamMap>;

  const sampleItems: PantryItemDto[] = [
    {
      id: 'item-1',
      userId: 'user-1',
      productId: 'prod-1',
      productName: 'Leche Entera',
      quantity: 2,
      unit: 'litros',
      expirationDate: '2026-11-15T00:00:00Z',
      state: PantryItemState.Active,
    },
    {
      id: 'item-2',
      userId: 'user-1',
      productId: 'prod-2',
      productName: 'Yogur Natural',
      quantity: null,
      unit: null,
      expirationDate: null,
      state: PantryItemState.Active,
    },
    {
      id: 'item-3',
      userId: 'user-1',
      productId: 'prod-3',
      productName: 'Fideos Tallarines',
      quantity: 500,
      unit: 'g',
      expirationDate: '2026-10-10T00:00:00Z',
      state: PantryItemState.Consumed,
    },
  ];

  beforeEach(async () => {
    getListSubject = new Subject<PagedResultDto<PantryItemDto>>();
    queryParamMapSubject = new BehaviorSubject<ParamMap>(convertToParamMap({}));

    pantryServiceMock = {
      getList: vi.fn().mockImplementation(() => getListSubject.asObservable()),
      create: vi.fn(),
      update: vi.fn(),
      consume: vi.fn(),
      delete: vi.fn(),
    };

    productServiceMock = {
      getList: vi.fn().mockReturnValue(of({ items: [], totalCount: 0 })),
    };

    routerMock = {
      navigate: vi.fn().mockResolvedValue(true),
    };

    confirmationServiceMock = {
      warn: vi.fn(),
    };

    localizationServiceMock = {
      instant: vi.fn((key: string) => defaultLocalizedUnits[key] ?? key),
    };

    await TestBed.configureTestingModule({
      imports: [PantryComponent],
      providers: [
        { provide: LIST_QUERY_DEBOUNCE_TIME, useValue: 0 },
        { provide: PantryService, useValue: pantryServiceMock },
        { provide: ProductService, useValue: productServiceMock },
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: queryParamMapSubject.asObservable(),
            snapshot: { queryParamMap: convertToParamMap({}) },
          },
        },
        { provide: Router, useValue: routerMock },
        { provide: ConfirmationService, useValue: confirmationServiceMock },
        { provide: LocalizationService, useValue: localizationServiceMock },
      ],
    })
      .overrideComponent(PantryComponent, {
        remove: {
          imports: [LocalizationPipe, ModalComponent, ModalCloseDirective],
        },
        add: {
          imports: [MockLocalizationPipe, MockModalComponent, MockModalCloseDirective],
        },
      })
      .overrideComponent(MedicalDisclaimerComponent, {
        remove: {
          imports: [LocalizationPipe],
        },
        add: {
          imports: [MockLocalizationPipe],
        },
      })
      .compileComponents();

    fixture = TestBed.createComponent(PantryComponent);
    component = fixture.componentInstance;
  });

  // 1. Loading state & NOT empty
  it('should show loading state and NOT display empty message while request is pending', () => {
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('loading');

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('::Pantry:Loading');
    expect(compiled.textContent).not.toContain('::Pantry:Empty');
    expect(compiled.querySelector('.spinner-border')).not.toBeNull();
  });

  // 2. Error state & Retry
  it('should display error state and retry successfully', () => {
    fixture.detectChanges();

    getListSubject.error(new Error('Network error'));
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('::Pantry:ErrorLoading');
    expect(compiled.textContent).toContain('::Pantry:Retry');

    const retryCallCountBefore = pantryServiceMock.getList.mock.calls.length;

    // Simular nueva respuesta exitosa tras reintento
    const retrySubject = new Subject<PagedResultDto<PantryItemDto>>();
    pantryServiceMock.getList.mockReturnValueOnce(retrySubject.asObservable());

    const retryBtn = compiled.querySelector<HTMLButtonElement>('button.btn-outline-danger');
    expect(retryBtn).not.toBeNull();
    retryBtn?.click();
    fixture.detectChanges();

    expect(pantryServiceMock.getList.mock.calls.length).toBeGreaterThan(retryCallCountBefore);
    expect(component.viewStatus()).toBe('loading');

    retrySubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.pantryItems().length).toBe(3);
  });

  // 3. Empty state
  it('should show empty state when items list is empty', () => {
    fixture.detectChanges();

    getListSubject.next({ items: [], totalCount: 0 });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('empty');

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('::Pantry:Empty');
    expect(compiled.querySelector('.pantry-table')).toBeNull();
  });

  // 4. Results & RF-09 (missing fields handled with 'Not specified')
  it('should display items and handle missing fields with "Not specified" (RF-09)', () => {
    fixture.detectChanges();

    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.pantryItems().length).toBe(3);

    const compiled = fixture.nativeElement as HTMLElement;

    // Nombres de productos
    expect(compiled.textContent).toContain('Leche Entera');
    expect(compiled.textContent).toContain('Yogur Natural');
    expect(compiled.textContent).toContain('Fideos Tallarines');

    // RF-09: El ítem 2 tiene cantidad, unidad y fecha nulas -> debe mostrar '::Pantry:NotSpecified'
    expect(compiled.textContent).toContain('::Pantry:NotSpecified');

    // Estados visuales diferenciados
    expect(compiled.textContent).toContain('::Pantry:State:Active');
    expect(compiled.textContent).toContain('::Pantry:State:Consumed');
  });

  // 5. Validation in form: zero/negative quantity or invalid date prevents update call
  it('should not call update service when form has zero/negative quantity or invalid date', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    // Abrir formulario de edición para el primer ítem
    component.edit(sampleItems[0]);
    fixture.detectChanges();

    expect(component.isModalOpen()).toBe(true);

    // Caso A: Cantidad igual a 0
    component.form().patchValue({ quantity: 0 });
    expect(component.form().invalid).toBe(true);
    expect(component.form().get('quantity')?.hasError('min')).toBe(true);

    component.save();
    expect(pantryServiceMock.update).not.toHaveBeenCalled();

    // Caso B: Cantidad negativa (-2)
    component.form().patchValue({ quantity: -2 });
    expect(component.form().invalid).toBe(true);
    expect(component.form().get('quantity')?.hasError('min')).toBe(true);

    component.save();
    expect(pantryServiceMock.update).not.toHaveBeenCalled();

    // Caso C: Fecha de calendario inválida
    component.form().patchValue({ quantity: 5, expirationDate: '2026-02-31' });
    expect(component.form().invalid).toBe(true);
    expect(component.form().get('expirationDate')?.hasError('invalidDate')).toBe(true);

    component.save();
    expect(pantryServiceMock.update).not.toHaveBeenCalled();
  });

  // 6. Delete confirmation accepted
  it('should call delete service when confirmation is accepted', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    confirmationServiceMock.warn.mockReturnValue(of(Confirmation.Status.confirm));
    pantryServiceMock.delete.mockReturnValue(of(void 0));

    component.delete(sampleItems[0]);

    expect(confirmationServiceMock.warn).toHaveBeenCalledWith(
      '::Pantry:DeleteConfirmationMessage',
      '::Pantry:DeleteConfirmationTitle',
    );
    expect(pantryServiceMock.delete).toHaveBeenCalledWith('item-1', { skipHandleError: true });
  });

  // 7. Delete confirmation cancelled
  it('should NOT call delete service when confirmation is cancelled', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    confirmationServiceMock.warn.mockReturnValue(of(Confirmation.Status.reject));

    component.delete(sampleItems[0]);

    expect(confirmationServiceMock.warn).toHaveBeenCalledWith(
      '::Pantry:DeleteConfirmationMessage',
      '::Pantry:DeleteConfirmationTitle',
    );
    expect(pantryServiceMock.delete).not.toHaveBeenCalled();
  });

  // 8. Successful update closes modal and reloads list from server
  it('should update item, close modal and reload list when form is valid on save', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]);
    component.form().patchValue({
      quantity: 5,
      unit: 'litros',
      expirationDate: '2026-12-01',
    });

    const updatedItem: PantryItemDto = {
      ...sampleItems[0],
      quantity: 5,
      expirationDate: '2026-12-01T00:00:00Z',
    };
    pantryServiceMock.update.mockReturnValue(of(updatedItem));
    const callsBeforeSave = pantryServiceMock.getList.mock.calls.length;

    component.save();

    expect(pantryServiceMock.update).toHaveBeenCalledWith(
      'item-1',
      {
        quantity: 5,
        unit: 'litros',
        expirationDate: '2026-12-01',
        privateNotes: null,
      },
      { skipHandleError: true },
    );
    expect(component.isModalOpen()).toBe(false);
    expect(pantryServiceMock.getList.mock.calls.length).toBeGreaterThan(callsBeforeSave);

    getListSubject.next({
      items: [updatedItem, sampleItems[1], sampleItems[2]],
      totalCount: sampleItems.length,
    });
    fixture.detectChanges();
    expect(component.pantryItems().find(i => i.id === 'item-1')?.quantity).toBe(5);
  });

  // 9. Error on save retains form values and sets serverError
  it('should retain form values and set serverError when save fails', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]);
    component.form().patchValue({
      quantity: 10,
      unit: 'cajas',
      expirationDate: '2026-12-10',
    });

    pantryServiceMock.update.mockReturnValue(throwError(() => new Error('Server error')));

    component.save();

    expect(component.isSaving()).toBe(false);
    expect(component.isModalOpen()).toBe(true);
    expect(component.serverError()).toBe('::Pantry:SaveError');
    expect(component.form().value.quantity).toBe(10);
    expect(component.form().value.unit).toBe('cajas');
  });

  // 10. Mark as consumed opens date modal, reloads list with consumedDate and preserves item (Regla de Negocio 6)
  it('should mark item as consumed with date, reload list and preserve record (Regla de Negocio 6)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.markAsConsumed(sampleItems[0]);
    fixture.detectChanges();
    expect(component.isConsumeModalOpen()).toBe(true);
    expect((fixture.nativeElement as HTMLElement).querySelectorAll('#pantry-consumed-date').length).toBe(1);
    expect(component.consumeForm().get('consumedDate')?.value).toMatch(/^\d{4}-\d{2}-\d{2}$/);

    component.consumeForm().patchValue({ consumedDate: '2026-12-04' });

    const consumedItem: PantryItemDto = {
      ...sampleItems[0],
      state: PantryItemState.Consumed,
      consumedDate: '2026-12-04T00:00:00Z',
    };
    pantryServiceMock.consume.mockReturnValue(of(consumedItem));
    const callsBeforeConsume = pantryServiceMock.getList.mock.calls.length;

    component.submitConsume();

    expect(pantryServiceMock.consume).toHaveBeenCalledWith(
      'item-1',
      { consumedDate: '2026-12-04' },
      { skipHandleError: true },
    );
    expect(component.isConsumeModalOpen()).toBe(false);
    expect(pantryServiceMock.getList.mock.calls.length).toBeGreaterThan(callsBeforeConsume);

    getListSubject.next({
      items: [sampleItems[1], consumedItem, sampleItems[2]],
      totalCount: sampleItems.length,
    });
    fixture.detectChanges();

    const itemInState = component.pantryItems().find(i => i.id === 'item-1');
    expect(itemInState).toBeDefined();
    expect(itemInState?.state).toBe(PantryItemState.Consumed);
    expect(itemInState?.consumedDate).toBe('2026-12-04T00:00:00Z');
    expect(component.pantryItems().length).toBe(3);
  });

  // 10b. Expired item consume confirmation
  it('should confirm before opening consume modal when item is expired', () => {
    fixture.detectChanges();
    const expiredItem: PantryItemDto = {
      ...sampleItems[0],
      isExpired: true,
    };
    getListSubject.next({ items: [expiredItem], totalCount: 1 });
    fixture.detectChanges();

    confirmationServiceMock.warn.mockReturnValueOnce(of(Confirmation.Status.reject));
    component.markAsConsumed(expiredItem);

    expect(confirmationServiceMock.warn).toHaveBeenCalledWith(
      '::Pantry:ConsumeExpiredWarningMessage',
      '::Pantry:ConsumeExpiredWarningTitle',
    );
    expect(component.isConsumeModalOpen()).toBe(false);
    expect(pantryServiceMock.consume).not.toHaveBeenCalled();

    confirmationServiceMock.warn.mockReturnValueOnce(of(Confirmation.Status.confirm));
    component.markAsConsumed(expiredItem);
    expect(component.isConsumeModalOpen()).toBe(true);
  });

  // 10c. Preset unit selector + "Otra"
  it('should match preset units case-insensitively and require text when "Other" is selected', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit({ ...sampleItems[0], unit: 'kg' });
    expect(component.form().get('unitSelection')?.value).toBe('Kg');
    expect(component.form().valid).toBe(true);

    component.form().patchValue({ unitSelection: component.otherUnitOption, unit: '   ' });
    expect(component.form().hasError('customUnitRequired')).toBe(true);
    expect(component.form().invalid).toBe(true);

    component.form().patchValue({ unit: '  paquetes  ' });
    expect(component.form().valid).toBe(true);

    pantryServiceMock.update.mockReturnValue(of({ ...sampleItems[0], unit: 'paquetes' }));
    component.save();
    expect(pantryServiceMock.update).toHaveBeenCalledWith(
      'item-1',
      expect.objectContaining({ unit: 'paquetes' }),
      { skipHandleError: true },
    );
  });

  // 10d. No inline manual product creation in Create modal
  it('should not render inline manual product creation form or toggle in create modal', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.openCreateModal();
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.pantry-new-product-toggle')).toBeNull();
    expect(compiled.querySelector('.pantry-new-product-panel')).toBeNull();
  });

  // 10e. Filters: Category, State (Active/Consumed only) & Expiration + reset page to 1
  it('should offer only Active and Consumed in state filter, send combined filters and reset page', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const stateSelect = compiled.querySelector<HTMLSelectElement>('#pantry-filter-state');
    expect(stateSelect).not.toBeNull();
    const stateValues = Array.from(stateSelect?.options ?? []).map(o => o.value);
    expect(stateValues).toEqual(['', String(PantryItemState.Active), String(PantryItemState.Consumed)]);

    component.list.page = 2;

    const categorySelect = compiled.querySelector<HTMLSelectElement>('#pantry-filter-category')!;
    categorySelect.value = String(ItemCategory.Dairy);
    categorySelect.dispatchEvent(new Event('change'));

    expect(component.list.page).toBe(0);
    expect(pantryServiceMock.getList).toHaveBeenLastCalledWith(
      expect.objectContaining({
        category: ItemCategory.Dairy,
        state: undefined,
        isExpired: undefined,
      }),
      { skipHandleError: true },
    );

    stateSelect!.value = String(PantryItemState.Active);
    stateSelect!.dispatchEvent(new Event('change'));

    const expSelect = compiled.querySelector<HTMLSelectElement>('#pantry-filter-expiration')!;
    expSelect.value = 'false';
    expSelect.dispatchEvent(new Event('change'));

    expect(pantryServiceMock.getList).toHaveBeenLastCalledWith(
      expect.objectContaining({
        category: ItemCategory.Dairy,
        state: PantryItemState.Active,
        isExpired: false,
      }),
      { skipHandleError: true },
    );
  });

  // 10f. Filtered empty state & clear filters
  it('should show filtered empty state when filters yield 0 items and reset on clear', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const categorySelect = compiled.querySelector<HTMLSelectElement>('#pantry-filter-category')!;
    categorySelect.value = String(ItemCategory.Frozen);
    categorySelect.dispatchEvent(new Event('change'));

    getListSubject.next({ items: [], totalCount: 0 });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('empty');
    expect(compiled.textContent).toContain('::Pantry:EmptyFiltered');
    expect(compiled.textContent).not.toContain('::Pantry:Empty\n');

    const clearBtn = compiled.querySelector<HTMLButtonElement>('.pantry-clear-filters');
    expect(clearBtn).not.toBeNull();
    expect(clearBtn?.disabled).toBe(false);
    clearBtn?.click();

    expect(component.hasActiveFilters()).toBe(false);
    expect(pantryServiceMock.getList).toHaveBeenLastCalledWith(
      expect.objectContaining({
        category: undefined,
        state: undefined,
        isExpired: undefined,
      }),
      { skipHandleError: true },
    );
  });

  // 11. calendarDateValidator logic
  describe('calendarDateValidator', () => {
    it('should validate valid calendar dates', () => {
      expect(calendarDateValidator(new FormControl('2026-05-15'))).toBeNull();
      expect(calendarDateValidator(new FormControl('1999-12-31'))).toBeNull();
      expect(calendarDateValidator(new FormControl('2024-02-29'))).toBeNull(); // bisiesto
      expect(calendarDateValidator(new FormControl(null))).toBeNull();
      expect(calendarDateValidator(new FormControl(''))).toBeNull();
    });

    it('should reject invalid calendar dates and out of range years', () => {
      expect(calendarDateValidator(new FormControl('2026-02-29'))).toEqual({ invalidDate: true }); // no bisiesto
      expect(calendarDateValidator(new FormControl('2026-04-31'))).toEqual({ invalidDate: true }); // abril tiene 30
      expect(calendarDateValidator(new FormControl('1899-12-31'))).toEqual({ invalidDate: true }); // < 1900
      expect(calendarDateValidator(new FormControl('2101-01-01'))).toEqual({ invalidDate: true }); // > 2100
      expect(calendarDateValidator(new FormControl('not-a-date'))).toEqual({ invalidDate: true });
    });
  });

  // 12. Create modal (RF-10, RF-14, RF-09)
  describe('Create modal (RF-10, RF-14, RF-09)', () => {
    const catalogProducts: ProductDto[] = [
      { id: 'prod-1', name: 'Leche Entera', brand: 'La Serenísima', category: ItemCategory.Dairy },
      { id: 'prod-2', name: 'Pan Lactal', brand: null, category: ItemCategory.Bakery },
    ];

    it('should load products with formatted labels and handle loading, empty and error states with retry', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      fixture.detectChanges();

      const productsSubject = new Subject<PagedResultDto<ProductDto>>();
      productServiceMock.getList.mockReturnValueOnce(productsSubject.asObservable());

      component.openCreateModal();
      fixture.detectChanges();

      expect(component.isCreateModalOpen()).toBe(true);
      expect(component.productsStatus()).toBe('loading');
      expect(component.createForm().get('productId')?.disabled).toBe(true);
      expect(productServiceMock.getList).toHaveBeenCalledWith(
        { skipCount: 0, maxResultCount: 1000, sorting: 'name asc' },
        { skipHandleError: true },
      );

      // Estado vacío
      productsSubject.next({ items: [], totalCount: 0 });
      fixture.detectChanges();
      const compiled = fixture.nativeElement as HTMLElement;
      expect(component.productsStatus()).toBe('empty');
      expect(compiled.textContent).toContain('::Pantry:NoProductsAvailable');

      // Estado error
      productServiceMock.getList.mockReturnValueOnce(throwError(() => new Error('Catalog error')));
      component.loadProducts();
      fixture.detectChanges();
      expect(component.productsStatus()).toBe('error');
      expect(compiled.textContent).toContain('::Pantry:ErrorLoading');

      // Reintento exitoso con formato "Nombre — Marca" y "Nombre"
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );
      component.loadProducts();
      fixture.detectChanges();

      expect(component.productsStatus()).toBe('results');
      expect(component.createForm().get('productId')?.enabled).toBe(true);
      expect(component.productOptionLabel(catalogProducts[0])).toBe('Leche Entera — La Serenísima');
      expect(component.productOptionLabel(catalogProducts[1])).toBe('Pan Lactal');
      const productSelect = compiled.querySelector<HTMLSelectElement>('#create-pantry-product');
      const optionTexts = Array.from(productSelect?.options ?? []).map(o => o.textContent?.trim());
      expect(optionTexts).toContain('Leche Entera — La Serenísima');
      expect(optionTexts).toContain('Pan Lactal');
    });

    it('should validate createForm fields and block create call when invalid', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );

      component.openCreateModal();
      fixture.detectChanges();

      // Sin productId -> inválido
      expect(component.createForm().invalid).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      // productId válido con quantity null -> válido
      component.createForm().patchValue({ productId: 'prod-1', quantity: null });
      expect(component.createForm().valid).toBe(true);

      // Cantidad <= 0 rechazada
      component.createForm().patchValue({ quantity: 0 });
      expect(component.createForm().get('quantity')?.hasError('min')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      component.createForm().patchValue({ quantity: -3 });
      expect(component.createForm().get('quantity')?.hasError('min')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      // Unidad "Otra..." sin texto y excediendo 32 caracteres
      component.createForm().patchValue({
        quantity: 2,
        unitSelection: component.otherUnitOption,
        unit: '   ',
      });
      expect(component.createForm().hasError('customUnitRequired')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      component.createForm().patchValue({ unit: 'u'.repeat(33) });
      expect(component.createForm().get('unit')?.hasError('maxlength')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      // Fecha fuera de rango 1900..2100
      component.createForm().patchValue({ unitSelection: 'Kg', unit: '', expirationDate: '2105-01-01' });
      expect(component.createForm().get('expirationDate')?.hasError('invalidDate')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();

      // Notas privadas > 500 caracteres
      component.createForm().patchValue({
        expirationDate: '2026-12-15',
        privateNotes: 'n'.repeat(501),
      });
      expect(component.createForm().get('privateNotes')?.hasError('maxlength')).toBe(true);
      component.submitCreate();
      expect(pantryServiceMock.create).not.toHaveBeenCalled();
    });

    it('should submit normalized payload, close modal and reload from page 1', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );

      component.list.page = 2;
      component.openCreateModal();
      fixture.detectChanges();

      component.createForm().patchValue({
        productId: 'prod-1',
        quantity: null,
        unitSelection: '',
        unit: '',
        expirationDate: null,
        privateNotes: '   ',
      });

      pantryServiceMock.create.mockReturnValueOnce(of(sampleItems[0]));
      const callsBeforeCreate = pantryServiceMock.getList.mock.calls.length;

      component.submitCreate();

      expect(pantryServiceMock.create).toHaveBeenCalledWith(
        {
          productId: 'prod-1',
          quantity: null,
          unit: null,
          expirationDate: null,
          privateNotes: null,
        },
        { skipHandleError: true },
      );
      expect(component.isCreateModalOpen()).toBe(false);
      expect(component.list.page).toBe(0);
      expect(pantryServiceMock.getList.mock.calls.length).toBeGreaterThan(callsBeforeCreate);
    });

    it('should keep create modal open, retain values and show server error when create fails', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );

      component.openCreateModal();
      fixture.detectChanges();

      component.createForm().patchValue({
        productId: 'prod-1',
        quantity: 3,
        unitSelection: 'Kg',
        expirationDate: '2026-12-20',
        privateNotes: 'Guardar en heladera',
      });

      pantryServiceMock.create.mockReturnValueOnce(throwError(() => new Error('Server error')));

      component.submitCreate();
      fixture.detectChanges();

      expect(component.isCreating()).toBe(false);
      expect(component.isCreateModalOpen()).toBe(true);
      expect(component.createServerError()).toBe('::Pantry:SaveError');
      expect(component.createForm().get('productId')?.value).toBe('prod-1');
      expect(component.createForm().get('quantity')?.value).toBe(3);
      expect(component.createForm().get('privateNotes')?.value).toBe('Guardar en heladera');
      expect((fixture.nativeElement as HTMLElement).textContent).toContain('::Pantry:SaveError');
    });
  });

  // 13. Query param ?addProductId (RF-10)
  describe('Query param ?addProductId (RF-10)', () => {
    const catalogProducts: ProductDto[] = [
      { id: 'prod-abc', name: 'Avena Arrollada', brand: 'Quaker', category: ItemCategory.DryGoods },
    ];

    it('should auto-open create modal, preselect existing product and clean URL', () => {
      fixture.detectChanges();
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );

      queryParamMapSubject.next(convertToParamMap({ addProductId: 'PROD-ABC' }));
      fixture.detectChanges();

      expect(component.isCreateModalOpen()).toBe(true);
      expect(component.createForm().get('productId')?.value).toBe('prod-abc');
      expect(routerMock.navigate).toHaveBeenCalledWith(
        [],
        expect.objectContaining({
          queryParams: { addProductId: null },
          queryParamsHandling: 'merge',
          replaceUrl: true,
        }),
      );
    });

    it('should open create modal with empty selection and clean URL when addProductId does not exist', () => {
      fixture.detectChanges();
      productServiceMock.getList.mockReturnValueOnce(
        of({ items: catalogProducts, totalCount: catalogProducts.length }),
      );

      queryParamMapSubject.next(convertToParamMap({ addProductId: 'non-existent-id' }));
      fixture.detectChanges();

      expect(component.isCreateModalOpen()).toBe(true);
      expect(component.createForm().get('productId')?.value).toBe('');
      expect(component.createServerError()).toBeNull();
      expect(routerMock.navigate).toHaveBeenCalledWith(
        [],
        expect.objectContaining({
          queryParams: { addProductId: null },
          queryParamsHandling: 'merge',
          replaceUrl: true,
        }),
      );
    });
  });

  // 14. Expiration visual states & activeWarnings (RF-13, RF-09, BR-006)
  describe('Expiration visual states & activeWarnings (RF-13, RF-09, BR-006)', () => {
    it('should render expired, expiring soon, valid and missing expiration states in desktop and mobile views', () => {
      fixture.detectChanges();
      const items: PantryItemDto[] = [
        {
          id: 'exp-1',
          productName: 'Leche Vencida',
          state: PantryItemState.Active,
          expirationDate: '2026-11-01T00:00:00',
          isExpired: true,
          isExpiringSoon: false,
        },
        {
          id: 'soon-1',
          productName: 'Yogur Próximo',
          state: PantryItemState.Active,
          expirationDate: '2026-11-10T00:00:00',
          isExpired: false,
          isExpiringSoon: true,
        },
        {
          id: 'valid-1',
          productName: 'Arroz Vigente',
          state: PantryItemState.Active,
          expirationDate: '2026-12-20T00:00:00',
          isExpired: false,
          isExpiringSoon: false,
        },
        {
          id: 'nodate-1',
          productName: 'Sal Fina',
          state: PantryItemState.Active,
          expirationDate: null,
          isExpired: false,
          isExpiringSoon: false,
        },
      ];

      getListSubject.next({ items, totalCount: items.length });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const table = compiled.querySelector('.pantry-table')!;
      const cards = Array.from(compiled.querySelectorAll('.pantry-card'));

      // Desktop (.pantry-table)
      expect(table.querySelectorAll('tr.pantry-row-expired').length).toBe(1);
      expect(table.querySelectorAll('tr.pantry-row-expiring-soon').length).toBe(1);
      expect(table.querySelector('.badge.bg-danger')?.textContent).toContain('::Pantry:Expired');
      expect(table.querySelector('.badge.bg-warning')?.textContent).toContain('::Pantry:ExpiringSoon');
      expect(table.textContent).toContain('::Pantry:ValidExpiration');
      expect(table.textContent).toContain('::Pantry:NotSpecified');
      expect(table.textContent).toContain('01/11/2026');
      expect(table.textContent).toContain('10/11/2026');
      expect(table.textContent).toContain('20/12/2026');

      // Mobile (.pantry-card)
      expect(cards.filter(c => c.classList.contains('pantry-card-expired')).length).toBe(1);
      expect(cards.filter(c => c.classList.contains('pantry-card-expiring-soon')).length).toBe(1);
      expect(cards[0].querySelector('.badge.bg-danger')?.textContent).toContain('::Pantry:Expired');
      expect(cards[1].querySelector('.badge.bg-warning')?.textContent).toContain('::Pantry:ExpiringSoon');
      expect(cards[2].textContent).toContain('::Pantry:ValidExpiration');
      expect(cards[3].textContent).toContain('::Pantry:NotSpecified');
    });

    it('should omit expiration highlights/badges on Consumed and Discarded items and show consumedDate or NotSpecified (BR-006)', () => {
      fixture.detectChanges();
      const items: PantryItemDto[] = [
        {
          id: 'cons-1',
          productName: 'Queso Consumido',
          state: PantryItemState.Consumed,
          expirationDate: '2026-11-01T00:00:00',
          consumedDate: '2026-11-05T00:00:00',
          isExpired: true,
          isExpiringSoon: false,
        },
        {
          id: 'cons-2',
          productName: 'Fideos Históricos',
          state: PantryItemState.Consumed,
          expirationDate: '2026-11-02T00:00:00',
          consumedDate: null,
          isExpired: false,
          isExpiringSoon: true,
        },
        {
          id: 'disc-1',
          productName: 'Tomate Descartado',
          state: PantryItemState.Discarded,
          expirationDate: '2026-11-01T00:00:00',
          isExpired: true,
          isExpiringSoon: false,
        },
      ];

      getListSubject.next({ items, totalCount: items.length });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const table = compiled.querySelector('.pantry-table')!;
      const cards = Array.from(compiled.querySelectorAll('.pantry-card'));

      // Sin resaltados ni badges de vencimiento en desktop ni mobile
      expect(table.querySelector('.pantry-row-expired')).toBeNull();
      expect(table.querySelector('.pantry-row-expiring-soon')).toBeNull();
      expect(compiled.querySelector('.pantry-card-expired')).toBeNull();
      expect(compiled.querySelector('.pantry-card-expiring-soon')).toBeNull();
      expect(table.textContent).not.toContain('::Pantry:Expired');
      expect(table.textContent).not.toContain('::Pantry:ExpiringSoon');
      expect(table.textContent).not.toContain('::Pantry:ValidExpiration');

      // ConsumedDate formateada vs NotSpecified + estado Discarded
      expect(table.textContent).toContain('05/11/2026');
      expect(table.textContent).toContain('::Pantry:NotSpecified');
      expect(table.textContent).toContain('::Pantry:State:Discarded');
      expect(cards[0].textContent).toContain('05/11/2026');
      expect(cards[1].textContent).toContain('::Pantry:NotSpecified');
      expect(cards[2].textContent).toContain('::Pantry:State:Discarded');
    });

    it('should render activeWarnings differentiating Expiration and DietaryPreference alerts in desktop and mobile views', () => {
      fixture.detectChanges();
      const items: PantryItemDto[] = [
        {
          id: 'warn-1',
          productName: 'Galletitas Dulces',
          state: PantryItemState.Active,
          expirationDate: '2026-11-01T00:00:00',
          isExpired: true,
          activeWarnings: [
            { id: 'w-1', warningType: 'Expiration', message: 'Vencido el 01/11/2026' },
            {
              id: 'w-2',
              warningType: 'DietaryPreference',
              message: 'Advertencia informativa: coincidencia detectada con sus preferencias: gluten',
            },
            {
              id: 'w-4',
              warningType: 'DietaryPreference',
              message:
                'No verificable: faltan datos de ingredientes o alérgenos para contrastar con sus preferencias.',
            },
          ],
        },
        {
          id: 'warn-2',
          productName: 'Manteca',
          state: PantryItemState.Active,
          expirationDate: '2026-11-10T00:00:00',
          isExpired: false,
          isExpiringSoon: true,
          activeWarnings: [
            { id: 'w-3', warningType: 'Expiration', message: 'Próximo a vencer el 10/11/2026' },
            { id: 'w-5', warningType: 'DietaryPreference', message: 'Mensaje personalizado de prueba' },
          ],
        },
      ];

      getListSubject.next({ items, totalCount: items.length });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const tableWarnings = compiled.querySelector('.pantry-table .pantry-warnings')!;
      const cardWarnings = compiled.querySelector('.pantry-card .pantry-warnings')!;

      expect(tableWarnings.textContent).toContain('::Pantry:Warning:ExpiredOn:01/11/2026');
      expect(tableWarnings.textContent).toContain('::Pantry:Warning:DietaryMatch:gluten');
      expect(tableWarnings.textContent).toContain('::Pantry:Warning:DietaryUnverifiable');
      expect(tableWarnings.querySelector('.fa-exclamation-circle')).not.toBeNull();
      expect(tableWarnings.querySelector('.fa-info-circle')).not.toBeNull();

      expect(cardWarnings.textContent).toContain('::Pantry:Warning:ExpiredOn:01/11/2026');
      expect(cardWarnings.textContent).toContain('::Pantry:Warning:DietaryMatch:gluten');
      expect(cardWarnings.textContent).toContain('::Pantry:Warning:DietaryUnverifiable');
      expect(cardWarnings.querySelector('.fa-exclamation-circle')).not.toBeNull();
      expect(cardWarnings.querySelector('.fa-info-circle')).not.toBeNull();

      const allTableWarnings = compiled.querySelectorAll('.pantry-table .pantry-warnings');
      expect(allTableWarnings[1].textContent).toContain('::Pantry:Warning:ExpiringSoonOn:10/11/2026');
      expect(allTableWarnings[1].textContent).toContain('Mensaje personalizado de prueba');
      expect(allTableWarnings[1].querySelector('.fa-exclamation-triangle')).not.toBeNull();
    });

    it('should scope parseWarningLocalization by warningType and handle blank or mismatched warnings safely', () => {
      expect(
        component.parseWarningLocalization({
          id: 'm-1',
          warningType: 'DietaryPreference',
          message: 'Vencido el 01/11/2026',
        }),
      ).toBeNull();

      expect(
        component.parseWarningLocalization({
          id: 'm-2',
          warningType: 'Expiration',
          message: 'Advertencia informativa: coincidencia detectada con sus preferencias: gluten',
        }),
      ).toBeNull();

      expect(
        component.parseWarningLocalization({
          id: 'm-3',
          warningType: 'Expiration',
          message: '   ',
        }),
      ).toBeNull();

      expect(
        component.parseWarningLocalization({
          id: 'm-4',
          warningType: undefined,
          message: 'Próximo a vencer el 15/12/2026',
        }),
      ).toEqual({ key: '::Pantry:Warning:ExpiringSoonOn', param: '15/12/2026' });
    });
  });

  // 15. Private notes (RF-14, RF-09)
  describe('Private notes (RF-14, RF-09)', () => {
    it('should display privateNotes vs NoNotes and toggle expansion for long or multiline notes in desktop and mobile views', () => {
      fixture.detectChanges();
      const longNote = 'Nota extensa de prueba '.repeat(7).trim(); // > 120 chars
      const multilineNote = 'Línea 1\nLínea 2\nLínea 3\nLínea 4'; // > 3 lines
      const items: PantryItemDto[] = [
        { id: 'note-long', productName: 'Café Molido', state: PantryItemState.Active, privateNotes: longNote },
        { id: 'note-multi', productName: 'Té Verde', state: PantryItemState.Active, privateNotes: multilineNote },
        { id: 'note-null', productName: 'Azúcar', state: PantryItemState.Active, privateNotes: null },
      ];

      getListSubject.next({ items, totalCount: items.length });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const table = compiled.querySelector('.pantry-table')!;
      const cards = Array.from(compiled.querySelectorAll('.pantry-card'));

      expect(table.textContent).toContain(longNote);
      expect(table.textContent).toContain('::Pantry:NoNotes');
      expect(cards[0].textContent).toContain(longNote);
      expect(cards[2].textContent).toContain('::Pantry:NoNotes');

      expect(table.querySelectorAll('.pantry-note-clamped').length).toBe(2);
      expect(cards[0].querySelector('.pantry-note-clamped')).not.toBeNull();
      expect(cards[1].querySelector('.pantry-note-clamped')).not.toBeNull();

      const firstToggle = table.querySelector<HTMLButtonElement>('.pantry-note-toggle')!;
      expect(firstToggle.getAttribute('aria-expanded')).toBe('false');

      firstToggle.click();
      fixture.detectChanges();

      expect(component.isNoteExpanded('note-long')).toBe(true);
      expect(firstToggle.getAttribute('aria-expanded')).toBe('true');
      expect(table.querySelectorAll('.pantry-note-clamped').length).toBe(1);
      expect(cards[0].querySelector('.pantry-note-clamped')).toBeNull();
    });

    it('should preload privateNotes in edit modal, reject over 500 chars and normalize whitespace to null on save', () => {
      fixture.detectChanges();
      const itemWithNotes: PantryItemDto = {
        ...sampleItems[0],
        privateNotes: 'Abrir antes del viernes',
      };
      getListSubject.next({ items: [itemWithNotes], totalCount: 1 });
      fixture.detectChanges();

      component.edit(itemWithNotes);
      fixture.detectChanges();

      expect(component.form().get('privateNotes')?.value).toBe('Abrir antes del viernes');
      expect(component.editNotesLength).toBe('Abrir antes del viernes'.length);

      component.form().patchValue({ privateNotes: 'x'.repeat(501) });
      expect(component.form().get('privateNotes')?.hasError('maxlength')).toBe(true);
      component.save();
      expect(pantryServiceMock.update).not.toHaveBeenCalled();

      component.form().patchValue({ privateNotes: '    ' });
      expect(component.form().valid).toBe(true);
      pantryServiceMock.update.mockReturnValueOnce(of({ ...itemWithNotes, privateNotes: null }));
      const callsBefore = pantryServiceMock.getList.mock.calls.length;

      component.save();

      expect(pantryServiceMock.update).toHaveBeenCalledWith(
        'item-1',
        expect.objectContaining({ privateNotes: null }),
        { skipHandleError: true },
      );
      expect(pantryServiceMock.getList.mock.calls.length).toBeGreaterThan(callsBefore);
    });
  });

  // 16. Custom unit preload in edit & server error in consume (Paso 7.1)
  it('should preload custom non-preset unit as Other in edit and retain consume modal on server error', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    // Precarga de unidad personalizada no predeterminada -> "__OTHER__"
    component.edit({ ...sampleItems[0], unit: 'botellas' });
    expect(component.form().get('unitSelection')?.value).toBe(component.otherUnitOption);
    expect(component.form().get('unit')?.value).toBe('botellas');
    expect(component.isOtherUnitSelected(component.form())).toBe(true);

    // Error de servidor en submitConsume retiene el modal y muestra consumeServerError
    component.openConsumeModal(sampleItems[0]);
    component.consumeForm().patchValue({ consumedDate: '2026-12-04' });
    pantryServiceMock.consume.mockReturnValueOnce(throwError(() => new Error('Consume error')));

    component.submitConsume();
    fixture.detectChanges();

    expect(component.isConsuming()).toBe(false);
    expect(component.isConsumeModalOpen()).toBe(true);
    expect(component.consumeServerError()).toBe('::Pantry:SaveError');
    expect(component.consumeForm().get('consumedDate')?.value).toBe('2026-12-04');
  });

  // 17. CHG-05 DOM verification: Consume modal footer, MedicalDisclaimer (BR-001), Edit hidden on Consumed, Enum:ItemCategory
  describe('CHG-05 UI integrations (Consume modal, MedicalDisclaimer, Edit guard, Enum:ItemCategory)', () => {
    it('should render consume modal DOM with #pantry-consumed-date and submit via footer button', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      fixture.detectChanges();

      component.markAsConsumed(sampleItems[0]);
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      expect(compiled.querySelectorAll('#pantry-consumed-date').length).toBe(1);
      const dateInput = compiled.querySelector<HTMLInputElement>('#pantry-consumed-date');
      expect(dateInput).not.toBeNull();

      component.consumeForm().patchValue({ consumedDate: '2026-12-05' });
      fixture.detectChanges();

      pantryServiceMock.consume.mockReturnValueOnce(
        of({ ...sampleItems[0], state: PantryItemState.Consumed, consumedDate: '2026-12-05T00:00:00Z' }),
      );

      const confirmBtn = Array.from(compiled.querySelectorAll<HTMLButtonElement>('.mock-modal button.btn-success'))
        .find(btn => btn.textContent?.includes('::Pantry:ConfirmConsume'));
      expect(confirmBtn).toBeDefined();
      confirmBtn?.click();

      expect(pantryServiceMock.consume).toHaveBeenCalledWith(
        'item-1',
        { consumedDate: '2026-12-05' },
        { skipHandleError: true },
      );
      expect(component.isConsumeModalOpen()).toBe(false);
    });

    it('should render app-medical-disclaimer only when items have active DietaryPreference warnings (BR-001)', () => {
      fixture.detectChanges();
      const onlyExpirationItems: PantryItemDto[] = [
        {
          id: 'exp-only',
          productName: 'Yogur',
          state: PantryItemState.Active,
          activeWarnings: [{ id: 'w1', warningType: 'Expiration', message: 'Próximo a vencer' }],
        },
      ];
      getListSubject.next({ items: onlyExpirationItems, totalCount: 1 });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      expect(compiled.querySelector('app-medical-disclaimer')).toBeNull();

      const dietaryItems: PantryItemDto[] = [
        {
          id: 'diet-1',
          productName: 'Galletitas',
          state: PantryItemState.Active,
          activeWarnings: [{ id: 'w2', warningType: 'DietaryPreference', message: 'Coincidencia: gluten' }],
        },
      ];
      getListSubject.next({ items: dietaryItems, totalCount: 1 });
      fixture.detectChanges();

      expect(compiled.querySelector('app-medical-disclaimer')).not.toBeNull();
    });

    it('should hide Edit button for Consumed and Discarded items in desktop and mobile views and reuse Enum:ItemCategory', () => {
      fixture.detectChanges();
      const items: PantryItemDto[] = [
        { id: 'act-1', productName: 'Leche Activa', state: PantryItemState.Active },
        { id: 'con-1', productName: 'Arroz Consumido', state: PantryItemState.Consumed },
        { id: 'dis-1', productName: 'Tomate Descartado', state: PantryItemState.Discarded },
      ];
      getListSubject.next({ items, totalCount: 3 });
      fixture.detectChanges();

      const compiled = fixture.nativeElement as HTMLElement;
      const rows = Array.from(compiled.querySelectorAll('.pantry-table tbody tr'));
      const cards = Array.from(compiled.querySelectorAll('.pantry-card'));

      // Desktop rows: only Active row has edit button
      expect(rows[0].querySelector('button[title="::Pantry:EditItem"]')).not.toBeNull();
      expect(rows[1].querySelector('button[title="::Pantry:EditItem"]')).toBeNull();
      expect(rows[2].querySelector('button[title="::Pantry:EditItem"]')).toBeNull();

      // Mobile cards: only Active card has edit button
      expect(cards[0].textContent).toContain('::Pantry:EditItem');
      expect(cards[1].textContent).not.toContain('::Pantry:EditItem');
      expect(cards[2].textContent).not.toContain('::Pantry:EditItem');

      // Defensive guard in edit()
      component.edit(items[1]);
      expect(component.isModalOpen()).toBe(false);

      // Category filter options reuse Enum:ItemCategory.1..13
      const categorySelect = compiled.querySelector<HTMLSelectElement>('#pantry-filter-category')!;
      const optionTexts = Array.from(categorySelect.options).map(o => o.textContent?.trim());
      expect(optionTexts).toContain('::Enum:ItemCategory.1');
      expect(optionTexts).toContain('::Enum:ItemCategory.12');
      expect(optionTexts).toContain('::Enum:ItemCategory.13');
    });

    it('should send localized preset unit when UI is in English and preload both unidades and units in edit()', () => {
      fixture.detectChanges();
      getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
      fixture.detectChanges();

      localizationServiceMock.instant.mockImplementation((key: string) =>
        key === '::Pantry:Unit:Units' ? 'units' : (defaultLocalizedUnits[key] ?? key),
      );

      // Alta en inglés -> envía 'units'
      productServiceMock.getList.mockReturnValueOnce(
        of({
          items: [{ id: 'prod-1', name: 'Huevos', category: ItemCategory.Dairy }],
          totalCount: 1,
        }),
      );
      component.openCreateModal();
      component.createForm().patchValue({
        productId: 'prod-1',
        quantity: 6,
        unitSelection: 'units',
      });
      pantryServiceMock.create.mockReturnValueOnce(of({ ...sampleItems[0], unit: 'units' }));

      component.submitCreate();

      expect(pantryServiceMock.create).toHaveBeenCalledWith(
        expect.objectContaining({ unit: 'units' }),
        { skipHandleError: true },
      );

      // Edición precarga tanto 'unidades' como 'units' (case-insensitive) sin caer en "Otra..."
      for (const historicalUnit of ['unidades', 'UNIDADES', 'units', 'Units']) {
        component.edit({ ...sampleItems[0], unit: historicalUnit });
        expect(component.form().get('unitSelection')?.value).toBe('units');
        expect(component.isOtherUnitSelected(component.form())).toBe(false);
      }

      pantryServiceMock.update.mockReturnValueOnce(of({ ...sampleItems[0], unit: 'units' }));
      component.save();

      expect(pantryServiceMock.update).toHaveBeenCalledWith(
        'item-1',
        expect.objectContaining({ unit: 'units' }),
        { skipHandleError: true },
      );
    });
  });
});
