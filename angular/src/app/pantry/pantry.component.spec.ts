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
import { Subject, of, throwError } from 'rxjs';
import { Confirmation, ConfirmationService, ModalCloseDirective, ModalComponent } from '@abp/ng.theme.shared';
import { LIST_QUERY_DEBOUNCE_TIME, LocalizationPipe, PagedResultDto } from '@abp/ng.core';
import { PantryComponent, calendarDateValidator } from './pantry.component';
import { PantryItemDto, PantryItemState, PantryService } from '../proxy/pantry';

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
  imports: [NgTemplateOutlet],
  template: `
    @if (visible) {
      <div class="mock-modal">
        @if (headerTemplate) {
          <ng-container *ngTemplateOutlet="headerTemplate" />
        }
        @if (bodyTemplate) {
          <ng-container *ngTemplateOutlet="bodyTemplate" />
        }
        @if (footerTemplate) {
          <ng-container *ngTemplateOutlet="footerTemplate" />
        }
      </div>
    }
  `,
})
class MockModalComponent {
  @Input() visible = false;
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

describe('PantryComponent (Capa 7)', () => {
  let fixture: ComponentFixture<PantryComponent>;
  let component: PantryComponent;
  let pantryServiceMock: {
    getList: ReturnType<typeof vi.fn>;
    update: ReturnType<typeof vi.fn>;
    consume: ReturnType<typeof vi.fn>;
    delete: ReturnType<typeof vi.fn>;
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
      update: vi.fn(),
      consume: vi.fn(),
      delete: vi.fn(),
    };

    confirmationServiceMock = {
      warn: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [PantryComponent],
      providers: [
        { provide: LIST_QUERY_DEBOUNCE_TIME, useValue: 0 },
        { provide: PantryService, useValue: pantryServiceMock },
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

  // 2. Error state & Retry & (#27) clear pantryItems and totalCount
  it('should display error state, clear pantryItems/totalCount, and retry successfully (#27)', () => {
    fixture.detectChanges();

    // Simular que ya existían datos previos
    component.pantryItems.set(sampleItems);
    component.totalCount.set(sampleItems.length);

    getListSubject.error(new Error('Network error'));
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');
    // (#27) Verifica limpieza en catchError
    expect(component.pantryItems()).toEqual([]);
    expect(component.totalCount()).toBe(0);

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

  // 4. Results & RF-09 & (#24) DatePipe with UTC
  it('should display items, handle missing fields, and format date with UTC (#24)', () => {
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

    // (#24) Formato UTC de fecha dd/MM/yyyy: 2026-11-15T00:00:00Z -> 15/11/2026
    expect(compiled.textContent).toContain('15/11/2026');

    // Estados visuales diferenciados
    expect(compiled.textContent).toContain('::Pantry:State:Active');
    expect(compiled.textContent).toContain('::Pantry:State:Consumed');
  });

  // 5. (#4) Gate Edit button in table and mobile cards for inactive/consumed items
  it('should gate Edit button in both desktop table and mobile cards for consumed items (#4)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const rows = compiled.querySelectorAll<HTMLTableRowElement>('.pantry-table tbody tr');
    expect(rows.length).toBe(3);

    // Fila 0 (Active): tiene botón de editar
    const row0EditBtn = rows[0].querySelector('button.btn-outline-primary');
    expect(row0EditBtn).not.toBeNull();

    // Fila 2 (Consumed): NO debe tener botón de editar
    const row2EditBtn = rows[2].querySelector('button.btn-outline-primary');
    expect(row2EditBtn).toBeNull();

    // Mobile cards: tarjeta 2 (Consumed) no tiene botón de editar
    const cards = compiled.querySelectorAll<HTMLDivElement>('.pantry-card');
    expect(cards.length).toBe(3);
    const card2EditBtn = cards[2].querySelector('button.btn-outline-primary');
    expect(card2EditBtn).toBeNull();

    // Guard en edit(): llamar a edit con ítem consumido no abre modal
    component.edit(sampleItems[2]);
    expect(component.isModalOpen()).toBe(false);
  });

  // 6. (#5) Native badInput on quantity and expirationDate blocks save
  it('should detect native badInput, mark form invalid, block save, and show localized errors (#5)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]);
    fixture.detectChanges();

    expect(component.isModalOpen()).toBe(true);
    expect(component.form().valid).toBe(true);

    // Simular badInput en quantity
    const badQuantityEvent = {
      target: {
        validity: { badInput: true },
      },
    } as unknown as Event;

    component.onQuantityInput(badQuantityEvent);
    expect(component.form().controls.quantity.hasError('badInput')).toBe(true);
    expect(component.form().invalid).toBe(true);

    component.save();
    expect(pantryServiceMock.update).not.toHaveBeenCalled();

    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.textContent).toContain('::Pantry:Validation:QuantityNonNegative');

    // Restaurar quantity válido
    const goodQuantityEvent = {
      target: {
        validity: { badInput: false },
      },
    } as unknown as Event;
    component.onQuantityInput(goodQuantityEvent);
    expect(component.form().controls.quantity.hasError('badInput')).toBe(false);

    // Simular badInput en expirationDate
    const badExpirationEvent = {
      target: {
        validity: { badInput: true },
      },
    } as unknown as Event;

    component.onExpirationDateInput(badExpirationEvent);
    expect(component.form().controls.expirationDate.hasError('badInput')).toBe(true);
    expect(component.form().invalid).toBe(true);

    component.save();
    expect(pantryServiceMock.update).not.toHaveBeenCalled();

    fixture.detectChanges();
    expect(compiled.textContent).toContain('::Pantry:Validation:InvalidExpirationDate');
  });

  // 7. (#20) Step back to last valid page if current page becomes empty but totalCount > 0
  it('should step back to last valid page if current page is empty and totalCount > 0 (#20)', () => {
    fixture.detectChanges();

    component.list.page = 2; // Página 3 (0-indexed)
    component.list.maxResultCount = 10;

    // getList devuelve items vacíos para page=2, pero totalCount=15 (hay 2 páginas válidas: 0 y 1)
    getListSubject.next({ items: [], totalCount: 15 });

    // Math.max(0, Math.ceil(15 / 10) - 1) = Math.max(0, 2 - 1) = 1
    expect(component.list.page).toBe(1);
    // No debe haber entrado en 'results' con tabla vacía
    expect(component.viewStatus()).not.toBe('results');
  });

  // 8. (#21) Track per-item in-flight busy state and guard against double-click re-entry
  it('should track busyItemIds, guard markAsConsumed and delete against double-click re-entry (#21)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const consumeSubject = new Subject<PantryItemDto>();
    pantryServiceMock.consume.mockReturnValue(consumeSubject.asObservable());

    expect(component.isItemBusy('item-1')).toBe(false);

    // Primer clic en consume
    component.markAsConsumed(sampleItems[0]);
    expect(component.isItemBusy('item-1')).toBe(true);
    expect(pantryServiceMock.consume).toHaveBeenCalledTimes(1);

    // Segundo clic en consume mientras sigue en vuelo -> debe ser ignorado
    component.markAsConsumed(sampleItems[0]);
    expect(pantryServiceMock.consume).toHaveBeenCalledTimes(1);

    // Completar petición
    consumeSubject.next({ ...sampleItems[0], state: PantryItemState.Consumed });
    consumeSubject.complete();

    expect(component.isItemBusy('item-1')).toBe(false);

    // Verificación análoga para delete con confirmación
    confirmationServiceMock.warn.mockReturnValue(of(Confirmation.Status.confirm));
    const deleteSubject = new Subject<void>();
    pantryServiceMock.delete.mockReturnValue(deleteSubject.asObservable());

    component.delete(sampleItems[1]);
    expect(component.isItemBusy('item-2')).toBe(true);
    expect(pantryServiceMock.delete).toHaveBeenCalledTimes(1);

    // Segundo clic mientras delete está en vuelo
    component.delete(sampleItems[1]);
    expect(pantryServiceMock.delete).toHaveBeenCalledTimes(1);

    deleteSubject.next();
    deleteSubject.complete();
    expect(component.isItemBusy('item-2')).toBe(false);
  });

  // 9. (#22) Ignore modal close while isSaving() and verify selectedItem id on save success
  it('should ignore modal close during isSaving and verify selectedItem before closing (#22)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]);
    expect(component.isModalOpen()).toBe(true);

    component.isSaving.set(true);
    component.onModalVisibleChange(false);
    // Debe permanecer abierto porque isSaving es true
    expect(component.isModalOpen()).toBe(true);

    component.isSaving.set(false);
    component.onModalVisibleChange(false);
    expect(component.isModalOpen()).toBe(false);

    // Reabrir y simular que selectedItem cambió antes de responder el servidor
    component.edit(sampleItems[0]);
    const updateSubject = new Subject<PantryItemDto>();
    pantryServiceMock.update.mockReturnValue(updateSubject.asObservable());

    component.save();
    expect(component.isSaving()).toBe(true);

    // Simular que el ítem seleccionado cambió mientras guardaba
    component.selectedItem.set(sampleItems[1]);

    updateSubject.next({ ...sampleItems[0], quantity: 10 });
    updateSubject.complete();

    // El modal NO debe cerrarse porque selectedItem().id !== item.id
    expect(component.isModalOpen()).toBe(true);
  });

  // 10. (#27) Unify class.is-invalid to invalid && (touched || dirty)
  it('should show is-invalid class only when invalid and touched/dirty on all 3 inputs (#27)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    const quantityInput = compiled.querySelector<HTMLInputElement>('#pantry-quantity');
    const unitInput = compiled.querySelector<HTMLInputElement>('#pantry-unit');
    const expirationInput = compiled.querySelector<HTMLInputElement>('#pantry-expiration');

    expect(quantityInput).not.toBeNull();
    expect(unitInput).not.toBeNull();
    expect(expirationInput).not.toBeNull();

    // Inicialmente los controles son válidos y prístinos -> no tienen is-invalid
    expect(quantityInput?.classList.contains('is-invalid')).toBe(false);
    expect(unitInput?.classList.contains('is-invalid')).toBe(false);
    expect(expirationInput?.classList.contains('is-invalid')).toBe(false);

    // Invalidar quantity sin tocarlo ni ensuciarlo -> no debe tener is-invalid
    component.form().controls.quantity.setValue(-5);
    expect(component.form().controls.quantity.invalid).toBe(true);
    fixture.detectChanges();
    expect(quantityInput?.classList.contains('is-invalid')).toBe(false);

    // Marcar como touched -> ahora sí tiene is-invalid
    component.form().controls.quantity.markAsTouched();
    fixture.detectChanges();
    expect(quantityInput?.classList.contains('is-invalid')).toBe(true);

    // Invalidar unit y marcar dirty
    component.form().controls.unit.setValue('a'.repeat(33));
    component.form().controls.unit.markAsDirty();
    fixture.detectChanges();
    expect(unitInput?.classList.contains('is-invalid')).toBe(true);

    // Invalidar expirationDate y marcar touched
    component.form().controls.expirationDate.setValue('2026-02-31');
    component.form().controls.expirationDate.markAsTouched();
    fixture.detectChanges();
    expect(expirationInput?.classList.contains('is-invalid')).toBe(true);
  });

  // 11. Delete confirmation accepted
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

  // 12. Delete confirmation cancelled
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

  // 13. Successful update closes modal, updates item, and preserves privateNotes
  it('should update item, preserve privateNotes, and close modal when form is valid on save', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const itemWithNotes: PantryItemDto = {
      ...sampleItems[0],
      privateNotes: 'Notas guardadas previamente',
    };
    component.edit(itemWithNotes);
    component.form().patchValue({
      quantity: 5,
      unit: 'litros',
      expirationDate: '2026-12-01',
    });

    const updatedItem: PantryItemDto = {
      ...itemWithNotes,
      quantity: 5,
      expirationDate: '2026-12-01T00:00:00Z',
    };
    pantryServiceMock.update.mockReturnValue(of(updatedItem));

    component.save();

    expect(pantryServiceMock.update).toHaveBeenCalledWith(
      'item-1',
      {
        quantity: 5,
        unit: 'litros',
        expirationDate: '2026-12-01',
        privateNotes: 'Notas guardadas previamente',
      },
      { skipHandleError: true },
    );
    expect(component.isModalOpen()).toBe(false);
    expect(component.pantryItems().find(i => i.id === 'item-1')?.quantity).toBe(5);
  });

  it('should fallback privateNotes to null when item has null or undefined privateNotes on save', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    component.edit(sampleItems[0]); // sampleItems[0].privateNotes is undefined
    component.form().patchValue({
      quantity: 3,
      unit: 'kg',
      expirationDate: '2026-12-05',
    });

    pantryServiceMock.update.mockReturnValue(of({ ...sampleItems[0], quantity: 3 }));

    component.save();

    expect(pantryServiceMock.update).toHaveBeenCalledWith(
      'item-1',
      {
        quantity: 3,
        unit: 'kg',
        expirationDate: '2026-12-05',
        privateNotes: null,
      },
      { skipHandleError: true },
    );
  });

  // 14. Error on save retains form values and sets serverError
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

  // 15. Mark as consumed updates state and preserves item (Regla de Negocio 6)
  it('should mark item as consumed and preserve record in list (Regla de Negocio 6)', () => {
    fixture.detectChanges();
    getListSubject.next({ items: sampleItems, totalCount: sampleItems.length });
    fixture.detectChanges();

    const consumedItem: PantryItemDto = {
      ...sampleItems[0],
      state: PantryItemState.Consumed,
    };
    pantryServiceMock.consume.mockReturnValue(of(consumedItem));

    component.markAsConsumed(sampleItems[0]);

    expect(pantryServiceMock.consume).toHaveBeenCalledWith('item-1');
    const itemInState = component.pantryItems().find(i => i.id === 'item-1');
    expect(itemInState).toBeDefined();
    expect(itemInState?.state).toBe(PantryItemState.Consumed);
    expect(component.pantryItems().length).toBe(3);
  });

  // 16. calendarDateValidator logic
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
