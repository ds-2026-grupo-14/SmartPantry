import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Component, Directive, EventEmitter, Input, Output, Pipe, PipeTransform } from '@angular/core';
import { FormControl } from '@angular/forms';
import { ActivatedRoute, Router, convertToParamMap } from '@angular/router';
import { Subject, of, throwError } from 'rxjs';
import { Confirmation, ConfirmationService, ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import { LIST_QUERY_DEBOUNCE_TIME, LocalizationPipe, PagedResultDto } from '@abp/ng.core';
import { PantryComponent, calendarDateValidator } from './pantry.component';
import { PantryItemDto, PantryItemState, PantryService } from '../proxy/pantry';
import { ItemCategory, ProductService } from '../proxy/products';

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
  selector: 'abp-modal',
  standalone: true,
  template: `
    @if (visible) {
      <div class="mock-modal">
        <ng-content select="[abpHeader]" />
        <ng-content select="[abpBody]" />
        <ng-content select="[abpFooter]" />
      </div>
    }
  `,
})
class MockModalComponent {
  @Input() visible = false;
  @Output() visibleChange = new EventEmitter<boolean>();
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

  let getListSubject: Subject<PagedResultDto<PantryItemDto>>;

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

    await TestBed.configureTestingModule({
      imports: [PantryComponent],
      providers: [
        { provide: LIST_QUERY_DEBOUNCE_TIME, useValue: 0 },
        { provide: PantryService, useValue: pantryServiceMock },
        { provide: ProductService, useValue: productServiceMock },
        {
          provide: ActivatedRoute,
          useValue: {
            queryParamMap: of(convertToParamMap({})),
            snapshot: { queryParamMap: convertToParamMap({}) },
          },
        },
        { provide: Router, useValue: routerMock },
        { provide: ConfirmationService, useValue: confirmationServiceMock },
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
    expect(pantryServiceMock.delete).toHaveBeenCalledWith('item-1');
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
    expect(component.isConsumeModalOpen()).toBe(true);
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
});
