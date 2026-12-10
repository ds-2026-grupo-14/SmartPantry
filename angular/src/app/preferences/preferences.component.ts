import {
  ChangeDetectionStrategy,
  Component,
  DestroyRef,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { FormControl, FormGroup, ReactiveFormsModule } from '@angular/forms';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { Subject, catchError, of, switchMap, tap } from 'rxjs';
import { LocalizationPipe } from '@abp/ng.core';
import { DietaryPreferenceService, UpdateDietaryPreferenceDto } from '../proxy/preferences';

export type PreferencesViewStatus = 'loading' | 'error' | 'empty' | 'results';

export const MAX_WATCHED_TERMS = 30;
export const MIN_TERM_LENGTH = 2;
export const MAX_TERM_LENGTH = 64;
export const MAX_SERIALIZED_WATCHED_TERMS_LENGTH = 1024;
export const TERM_SEPARATOR = ';';

/** Normaliza un término a minúsculas sin acentos ni espacios redundantes, replicando la regla de dominio. */
export function normalizeDietaryTerm(value: string): string {
  if (!value) {
    return '';
  }

  return value
    .replaceAll(';', '')
    .trim()
    .normalize('NFD')
    .replace(/\p{Mn}/gu, '')
    .toLowerCase()
    .replace(/\s+/g, ' ')
    .trim()
    .normalize('NFC');
}

@Component({
  selector: 'app-preferences',
  templateUrl: './preferences.component.html',
  styleUrl: './preferences.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [ReactiveFormsModule, LocalizationPipe],
})
export class PreferencesComponent {
  private readonly dietaryPreferenceService = inject(DietaryPreferenceService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly loadTrigger$ = new Subject<void>();
  private readonly showAlertsSwitch = viewChild<ElementRef<HTMLInputElement>>('showAlertsSwitch');

  readonly maxWatchedTerms = MAX_WATCHED_TERMS;
  readonly minTermLength = MIN_TERM_LENGTH;
  readonly maxTermLength = MAX_TERM_LENGTH;
  readonly maxSerializedWatchedTermsLength = MAX_SERIALIZED_WATCHED_TERMS_LENGTH;

  readonly viewStatus = signal<PreferencesViewStatus>('loading');
  readonly watchedTerms = signal<string[]>([]);
  readonly showAlertsOnScreen = signal<boolean>(true);
  readonly isSaving = signal<boolean>(false);
  readonly serverError = signal<string | null>(null);
  readonly clientValidationError = signal<string | null>(null);
  readonly saveSuccess = signal<boolean>(false);

  readonly termControl = new FormControl<string>('', { nonNullable: true });
  readonly addTermForm = new FormGroup({
    term: this.termControl,
  });

  constructor() {
    this.loadTrigger$
      .pipe(
        tap(() => {
          this.viewStatus.set('loading');
          this.serverError.set(null);
          this.clientValidationError.set(null);
          this.saveSuccess.set(false);
        }),
        switchMap(() =>
          this.dietaryPreferenceService.getMyPreferences({ skipHandleError: true }).pipe(
            tap(res => {
              const terms = [...(res.watchedTerms ?? [])];
              this.watchedTerms.set(terms);
              this.showAlertsOnScreen.set(res.showAlertsOnScreen ?? true);
              this.viewStatus.set(terms.length > 0 ? 'results' : 'empty');
            }),
            catchError(() => {
              this.viewStatus.set('error');
              return of(null);
            }),
          ),
        ),
        takeUntilDestroyed(this.destroyRef),
      )
      .subscribe();

    this.loadPreferences();
  }

  loadPreferences(): void {
    this.loadTrigger$.next();
  }

  retry(): void {
    this.loadPreferences();
  }

  addTerm(): boolean {
    const status = this.viewStatus();
    if (this.isSaving() || status === 'loading' || status === 'error') {
      return false;
    }

    this.saveSuccess.set(false);
    this.serverError.set(null);

    const rawValue = this.termControl.value;
    const normalized = normalizeDietaryTerm(rawValue);

    if (normalized.length < MIN_TERM_LENGTH || normalized.length > MAX_TERM_LENGTH) {
      this.clientValidationError.set('::Preferences:Validation:TermLength');
      return false;
    }

    const currentTerms = this.watchedTerms();

    if (currentTerms.includes(normalized)) {
      this.clientValidationError.set('::Preferences:Validation:DuplicateTerm');
      return false;
    }

    if (currentTerms.length >= MAX_WATCHED_TERMS) {
      this.clientValidationError.set('::Preferences:Validation:MaxTermsReached');
      return false;
    }

    const nextTerms = [...currentTerms, normalized];
    if (nextTerms.join(TERM_SEPARATOR).length > MAX_SERIALIZED_WATCHED_TERMS_LENGTH) {
      this.clientValidationError.set('::Preferences:Validation:MaxSerializedLength');
      return false;
    }

    const previousTerms = [...currentTerms];
    const previousShowAlerts = this.showAlertsOnScreen();
    const previousStatus = status;

    this.clientValidationError.set(null);
    this.watchedTerms.set(nextTerms);
    this.termControl.setValue('');
    this.viewStatus.set('results');

    this.persistPreferences(
      { watchedTerms: nextTerms, showAlertsOnScreen: previousShowAlerts },
      () => {
        this.watchedTerms.set(previousTerms);
        this.showAlertsOnScreen.set(previousShowAlerts);
        this.viewStatus.set(previousStatus);
        this.termControl.setValue(rawValue);
      },
    );

    return true;
  }

  removeTerm(term: string): void {
    const status = this.viewStatus();
    if (this.isSaving() || status === 'loading' || status === 'error') {
      return;
    }

    const previousTerms = [...this.watchedTerms()];
    if (!previousTerms.includes(term)) {
      return;
    }

    const previousShowAlerts = this.showAlertsOnScreen();
    const previousStatus = status;
    const nextTerms = previousTerms.filter(t => t !== term);

    this.saveSuccess.set(false);
    this.serverError.set(null);
    this.clientValidationError.set(null);
    this.watchedTerms.set(nextTerms);
    this.viewStatus.set(nextTerms.length > 0 ? 'results' : 'empty');

    this.persistPreferences(
      { watchedTerms: nextTerms, showAlertsOnScreen: previousShowAlerts },
      () => {
        this.watchedTerms.set(previousTerms);
        this.showAlertsOnScreen.set(previousShowAlerts);
        this.viewStatus.set(previousStatus);
      },
    );
  }

  onToggleAlertsEvent(event: Event): void {
    const checkbox = event.target as HTMLInputElement;
    if (this.isSaving() || this.viewStatus() === 'loading' || this.viewStatus() === 'error') {
      checkbox.checked = this.showAlertsOnScreen();
      return;
    }
    this.setShowAlertsOnScreen(checkbox.checked);
  }

  setShowAlertsOnScreen(enabled: boolean): void {
    const status = this.viewStatus();
    if (this.isSaving() || status === 'loading' || status === 'error') {
      return;
    }

    const previousShowAlerts = this.showAlertsOnScreen();
    if (enabled === previousShowAlerts) {
      return;
    }

    const previousTerms = [...this.watchedTerms()];
    const previousStatus = status;

    this.showAlertsOnScreen.set(enabled);
    this.saveSuccess.set(false);
    this.serverError.set(null);
    this.clientValidationError.set(null);

    this.persistPreferences(
      { watchedTerms: previousTerms, showAlertsOnScreen: enabled },
      () => {
        this.watchedTerms.set(previousTerms);
        this.showAlertsOnScreen.set(previousShowAlerts);
        this.viewStatus.set(previousStatus);
        const switchEl = this.showAlertsSwitch()?.nativeElement;
        if (switchEl) {
          switchEl.checked = previousShowAlerts;
        }
      },
    );
  }

  private persistPreferences(input: UpdateDietaryPreferenceDto, rollback: () => void): void {
    this.isSaving.set(true);
    this.serverError.set(null);
    this.saveSuccess.set(false);

    this.dietaryPreferenceService
      .updateMyPreferences(input, { skipHandleError: true })
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: updated => {
          const savedTerms = [...(updated.watchedTerms ?? [])];
          this.watchedTerms.set(savedTerms);
          this.showAlertsOnScreen.set(updated.showAlertsOnScreen ?? true);
          this.viewStatus.set(savedTerms.length > 0 ? 'results' : 'empty');
          this.isSaving.set(false);
          this.saveSuccess.set(true);
        },
        error: () => {
          rollback();
          this.isSaving.set(false);
          this.serverError.set('::Preferences:SaveError');
        },
      });
  }
}
