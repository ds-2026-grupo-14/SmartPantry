import {
  AbstractControl,
  FormControl,
  FormGroup,
  ReactiveFormsModule,
  ValidationErrors,
  Validators,
} from '@angular/forms';
import { ChangeDetectionStrategy, Component, DestroyRef, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { NgbPaginationModule } from '@ng-bootstrap/ng-bootstrap';
import { catchError, finalize, of, switchMap, tap } from 'rxjs';
import { ListService, LocalizationPipe, PagedAndSortedResultRequestDto } from '@abp/ng.core';
import {
  Confirmation,
  ConfirmationService,
  ModalCloseDirective,
  ModalComponent,
} from '@abp/ng.theme.shared';
import { PantryItemDto, PantryItemState, PantryService, UpdatePantryItemDto } from '../proxy/pantry';

export type PantryViewStatus = 'loading' | 'error' | 'empty' | 'results';

export interface PantryEditForm {
  quantity: FormControl<number | null>;
  unit: FormControl<string>;
  expirationDate: FormControl<string | null>;
}

const MAX_UNIT_LENGTH = 32;
const MIN_YEAR = 1900;
const MAX_YEAR = 2100;

/** Valida que el valor (yyyy-MM-dd) sea una fecha de calendario real y razonable. */
export function calendarDateValidator(control: AbstractControl): ValidationErrors | null {
  const value = control.value as string | null;
  if (!value) {
    return null;
  }
  const match = /^(\d{4})-(\d{2})-(\d{2})$/.exec(value);
  if (!match) {
    return { invalidDate: true };
  }
  const [year, month, day] = [Number(match[1]), Number(match[2]), Number(match[3])];
  const date = new Date(year, month - 1, day);
  const isReal =
    date.getFullYear() === year && date.getMonth() === month - 1 && date.getDate() === day;
  return isReal && year >= MIN_YEAR && year <= MAX_YEAR ? null : { invalidDate: true };
}

@Component({
  selector: 'app-pantry',
  templateUrl: './pantry.component.html',
  styleUrl: './pantry.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    ReactiveFormsModule,
    NgbPaginationModule,
    ModalComponent,
    ModalCloseDirective,
    LocalizationPipe,
    DatePipe,
  ],
  providers: [ListService],
})
export class PantryComponent {
  readonly list = inject(ListService);
  private readonly pantryService = inject(PantryService);
  private readonly confirmation = inject(ConfirmationService);
  private readonly destroyRef = inject(DestroyRef);

  readonly PantryItemState = PantryItemState;
  readonly maxUnitLength = MAX_UNIT_LENGTH;

  viewStatus = signal<PantryViewStatus>('loading');
  pantryItems = signal<PantryItemDto[]>([]);
  totalCount = signal(0);
  selectedItem = signal<PantryItemDto | undefined>(undefined);
  form = signal<FormGroup<PantryEditForm>>(this.createForm());
  isModalOpen = signal(false);
  isSaving = signal(false);
  serverError = signal<string | null>(null);
  busyItemIds = signal<ReadonlySet<string>>(new Set());

  constructor() {
    this.list.maxResultCount = 10;

    this.list.query$
      .pipe(
        tap(() => this.viewStatus.set('loading')),
        switchMap((query: PagedAndSortedResultRequestDto) =>
          this.pantryService.getList(query, { skipHandleError: true }).pipe(
            tap(res => {
              const items = res.items ?? [];
              const totalCount = res.totalCount ?? 0;

              // (#20) Retroceder si la página actual quedó vacía tras eliminaciones pero existen ítems
              if (totalCount > 0 && items.length === 0 && this.list.page > 0) {
                this.list.page = Math.max(0, Math.ceil(totalCount / this.list.maxResultCount) - 1);
                return;
              }

              this.pantryItems.set(items);
              this.totalCount.set(totalCount);
              this.viewStatus.set(totalCount > 0 ? 'results' : 'empty');
            }),
            catchError(() => {
              // (#27) Limpiar ítems y contador al pasar a estado de error
              this.pantryItems.set([]);
              this.totalCount.set(0);
              this.viewStatus.set('error');
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.list.get();
  }

  get currentPage(): number {
    return this.list.page + 1;
  }

  get pageSize(): number {
    return this.list.maxResultCount;
  }

  onPageChange(page: number) {
    this.list.page = page - 1;
  }

  retry() {
    this.list.get();
  }

  isActive(item: PantryItemDto): boolean {
    return item.state === PantryItemState.Active;
  }

  stateKey(item: PantryItemDto): string {
    switch (item.state) {
      case PantryItemState.Consumed:
        return '::Pantry:State:Consumed';
      case PantryItemState.Discarded:
        return '::Pantry:State:Discarded';
      default:
        return '::Pantry:State:Active';
    }
  }

  hasValue(value: unknown): boolean {
    return value !== null && value !== undefined && value !== '';
  }

  isItemBusy(id?: string): boolean {
    return id ? this.busyItemIds().has(id) : false;
  }

  private setItemBusy(id: string, busy: boolean): void {
    this.busyItemIds.update(current => {
      const next = new Set(current);
      if (busy) {
        next.add(id);
      } else {
        next.delete(id);
      }
      return next;
    });
  }

  private createForm(item?: PantryItemDto): FormGroup<PantryEditForm> {
    return new FormGroup<PantryEditForm>({
      quantity: new FormControl<number | null>(item?.quantity ?? null, {
        validators: [Validators.min(0)],
      }),
      unit: new FormControl<string>(item?.unit ?? '', {
        nonNullable: true,
        validators: [Validators.maxLength(MAX_UNIT_LENGTH)],
      }),
      expirationDate: new FormControl<string | null>(
        item?.expirationDate ? item.expirationDate.substring(0, 10) : null,
        {
          validators: [calendarDateValidator],
        },
      ),
    });
  }

  onModalVisibleChange(visible: boolean): void {
    // (#22) Ignora el cierre del modal mientras se está guardando
    if (!visible && this.isSaving()) {
      return;
    }
    this.isModalOpen.set(visible);
  }

  onQuantityInput(event: Event): void {
    // (#5) Detecta badInput nativo de type="number"
    const input = event.target as HTMLInputElement | null;
    const control = this.form().controls.quantity;
    if (!input || !control) {
      return;
    }
    if (input.validity.badInput) {
      control.setErrors({ ...(control.errors ?? {}), badInput: true });
    } else if (control.hasError('badInput')) {
      const { badInput, ...rest } = control.errors ?? {};
      control.setErrors(Object.keys(rest).length > 0 ? rest : null);
    }
  }

  onExpirationDateInput(event: Event): void {
    // (#5) Detecta badInput nativo de type="date"
    const input = event.target as HTMLInputElement | null;
    const control = this.form().controls.expirationDate;
    if (!input || !control) {
      return;
    }
    if (input.validity.badInput) {
      control.setErrors({ ...(control.errors ?? {}), badInput: true });
    } else if (control.hasError('badInput')) {
      const { badInput, ...rest } = control.errors ?? {};
      control.setErrors(Object.keys(rest).length > 0 ? rest : null);
    }
  }

  edit(item: PantryItemDto): void {
    // (#4) Gate de edición si no está activo
    if (!this.isActive(item) || this.isItemBusy(item.id)) {
      return;
    }
    this.selectedItem.set(item);
    this.serverError.set(null);
    this.form.set(this.createForm(item));
    this.isModalOpen.set(true);
  }

  save(): void {
    const form = this.form();
    const item = this.selectedItem();
    if (!item?.id || form.invalid || this.isSaving()) {
      form.markAllAsTouched();
      return;
    }

    const value = form.getRawValue();
    const input: UpdatePantryItemDto = {
      quantity: this.hasValue(value.quantity) ? Number(value.quantity) : null,
      unit: value.unit.trim() ? value.unit.trim() : null,
      expirationDate: value.expirationDate || null,
      privateNotes: item.privateNotes ?? null,
    };

    this.isSaving.set(true);
    this.serverError.set(null);
    this.pantryService.update(item.id, input, { skipHandleError: true }).subscribe({
      next: updated => {
        this.pantryItems.update(items => items.map(i => (i.id === updated.id ? updated : i)));
        this.isSaving.set(false);
        // (#22) Verificar que el modal pertenezca al mismo ítem antes de cerrarlo
        if (this.selectedItem()?.id === item.id) {
          this.isModalOpen.set(false);
        }
      },
      error: () => {
        // Se conservan los datos ingresados en el formulario ante el rechazo del servidor.
        this.isSaving.set(false);
        this.serverError.set('::Pantry:SaveError');
      },
    });
  }

  markAsConsumed(item: PantryItemDto): void {
    // (#21) Protección contra doble clic reentrante
    if (!item.id || this.isItemBusy(item.id)) {
      return;
    }
    const id = item.id;
    this.setItemBusy(id, true);
    this.pantryService
      .consume(id)
      .pipe(finalize(() => this.setItemBusy(id, false)))
      .subscribe({
        next: updated => {
          // El registro se conserva como historial (Regla de Negocio 6); solo cambia su estado.
          this.pantryItems.update(items => items.map(i => (i.id === updated.id ? updated : i)));
        },
      });
  }

  delete(item: PantryItemDto): void {
    // (#21) Protección contra doble clic reentrante
    if (!item.id || this.isItemBusy(item.id)) {
      return;
    }
    const id = item.id;
    this.confirmation
      .warn('::Pantry:DeleteConfirmationMessage', '::Pantry:DeleteConfirmationTitle')
      .subscribe(status => {
        if (status === Confirmation.Status.confirm) {
          if (this.isItemBusy(id)) {
            return;
          }
          this.setItemBusy(id, true);
          this.pantryService
            .delete(id)
            .pipe(finalize(() => this.setItemBusy(id, false)))
            .subscribe({
              next: () => {
                if (this.pantryItems().length === 1 && this.list.page > 0) {
                  this.list.page = this.list.page - 1;
                } else {
                  this.list.get();
                }
              },
            });
        }
      });
  }
}
