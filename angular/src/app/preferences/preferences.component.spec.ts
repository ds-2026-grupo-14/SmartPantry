import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Pipe, PipeTransform } from '@angular/core';
import { Subject, of, throwError } from 'rxjs';
import { LocalizationPipe } from '@abp/ng.core';
import {
  MAX_SERIALIZED_WATCHED_TERMS_LENGTH,
  MAX_TERM_LENGTH,
  MAX_WATCHED_TERMS,
  PreferencesComponent,
  TERM_SEPARATOR,
  normalizeDietaryTerm,
} from './preferences.component';
import { DietaryPreferenceDto, DietaryPreferenceService } from '../proxy/preferences';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined): string {
    return key ?? '';
  }
}

describe('PreferencesComponent (Bloque 2)', () => {
  let fixture: ComponentFixture<PreferencesComponent>;
  let component: PreferencesComponent;
  let getMyPreferencesSubject: Subject<DietaryPreferenceDto>;
  let serviceMock: {
    getMyPreferences: ReturnType<typeof vi.fn>;
    updateMyPreferences: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    getMyPreferencesSubject = new Subject<DietaryPreferenceDto>();

    serviceMock = {
      getMyPreferences: vi.fn().mockImplementation(() => getMyPreferencesSubject.asObservable()),
      updateMyPreferences: vi.fn().mockImplementation((dto: { watchedTerms: string[]; showAlertsOnScreen: boolean }) =>
        of({
          userId: 'user-1',
          watchedTerms: dto.watchedTerms,
          showAlertsOnScreen: dto.showAlertsOnScreen,
        }),
      ),
    };

    await TestBed.configureTestingModule({
      imports: [PreferencesComponent],
      providers: [{ provide: DietaryPreferenceService, useValue: serviceMock }],
    })
      .overrideComponent(PreferencesComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(PreferencesComponent);
    component = fixture.componentInstance;
  });

  it('should show loading state and ethical disclaimer (BR-001) without redundant action buttons', () => {
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('loading');

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('::Preferences:Loading');
    expect(el.textContent).not.toContain('::Preferences:Empty');
    expect(el.querySelector('.spinner-border')).not.toBeNull();
    expect(el.textContent).toContain('::Preferences:EthicalDisclaimerTitle');
    expect(el.textContent).toContain('::Preferences:EthicalDisclaimerText');

    expect(el.querySelector('a.account-profile-link')).toBeNull();
    expect(el.querySelector('a[href="/account/manage"]')).toBeNull();
    expect(el.querySelector('button.save-preferences-btn')).toBeNull();
  });

  it('should not render redundant save or manage-account buttons when loaded', () => {
    fixture.detectChanges();

    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('a.account-profile-link')).toBeNull();
    expect(el.querySelector('a[href="/account/manage"]')).toBeNull();
    expect(el.querySelector('button.save-preferences-btn')).toBeNull();
    expect(el.textContent).not.toContain('::Preferences:ManageAccountLink');
    expect(el.textContent).not.toContain('::Preferences:Save');
  });

  it('should display error state and recover when retry() is triggered', () => {
    fixture.detectChanges();

    getMyPreferencesSubject.error(new Error('Network failure'));
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('error');

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('::Preferences:ErrorLoading');

    const retrySubject = new Subject<DietaryPreferenceDto>();
    serviceMock.getMyPreferences.mockReturnValueOnce(retrySubject.asObservable());

    const retryButton = el.querySelector<HTMLButtonElement>('button.btn-outline-danger');
    expect(retryButton).not.toBeNull();
    retryButton?.click();
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('loading');
    expect(serviceMock.getMyPreferences).toHaveBeenCalledTimes(2);

    retrySubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten', 'mani'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');
    expect(component.watchedTerms()).toEqual(['gluten', 'mani']);
  });

  it('should display empty state when user has no watched terms configured', () => {
    fixture.detectChanges();

    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: [],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('empty');
    expect(component.watchedTerms()).toEqual([]);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('::Preferences:Empty');
    expect(el.querySelectorAll('.watched-term-chip').length).toBe(0);
  });

  it('should auto-save when removing terms via chip button and transition to empty', () => {
    fixture.detectChanges();

    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten', 'lactosa'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    expect(component.viewStatus()).toBe('results');

    const el = fixture.nativeElement as HTMLElement;
    let removeButtons = el.querySelectorAll<HTMLButtonElement>('.chip-remove-btn');
    expect(removeButtons.length).toBe(2);

    removeButtons[0].click();
    fixture.detectChanges();

    expect(serviceMock.updateMyPreferences).toHaveBeenNthCalledWith(
      1,
      { watchedTerms: ['lactosa'], showAlertsOnScreen: true },
      { skipHandleError: true },
    );
    expect(component.watchedTerms()).toEqual(['lactosa']);
    expect(component.viewStatus()).toBe('results');
    expect(component.saveSuccess()).toBe(true);

    removeButtons = el.querySelectorAll<HTMLButtonElement>('.chip-remove-btn');
    removeButtons[0].click();
    fixture.detectChanges();

    expect(serviceMock.updateMyPreferences).toHaveBeenNthCalledWith(
      2,
      { watchedTerms: [], showAlertsOnScreen: true },
      { skipHandleError: true },
    );
    expect(component.watchedTerms()).toEqual([]);
    expect(component.viewStatus()).toBe('empty');
    expect(component.saveSuccess()).toBe(true);
  });

  it('should normalize accents/case when adding a term, auto-save, and prevent duplicates', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: [],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    component.termControl.setValue('  Maní  ');
    expect(component.addTerm()).toBe(true);
    fixture.detectChanges();

    expect(serviceMock.updateMyPreferences).toHaveBeenCalledTimes(1);
    expect(serviceMock.updateMyPreferences).toHaveBeenCalledWith(
      { watchedTerms: ['mani'], showAlertsOnScreen: true },
      { skipHandleError: true },
    );
    expect(component.watchedTerms()).toEqual(['mani']);
    expect(component.viewStatus()).toBe('results');
    expect(component.termControl.value).toBe('');
    expect(component.clientValidationError()).toBeNull();
    expect(component.saveSuccess()).toBe(true);

    // Duplicado con mayúsculas y tilde -> debe ser bloqueado sin llamar al backend
    component.termControl.setValue('MANÍ');
    expect(component.addTerm()).toBe(false);
    fixture.detectChanges();

    expect(serviceMock.updateMyPreferences).toHaveBeenCalledTimes(1);
    expect(component.watchedTerms()).toEqual(['mani']);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:DuplicateTerm');
  });

  it('should reject terms shorter than 2 characters or longer than 64 characters without saving', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: [],
      showAlertsOnScreen: true,
    });

    // Vacío / 1 carácter / separador
    component.termControl.setValue('a');
    expect(component.addTerm()).toBe(false);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:TermLength');
    expect(component.watchedTerms()).toEqual([]);

    component.termControl.setValue(';');
    expect(component.addTerm()).toBe(false);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:TermLength');

    // Mayor a 64 caracteres
    component.termControl.setValue('x'.repeat(MAX_TERM_LENGTH + 1));
    expect(component.addTerm()).toBe(false);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:TermLength');
    expect(component.watchedTerms()).toEqual([]);
    expect(serviceMock.updateMyPreferences).not.toHaveBeenCalled();
  });

  it('should enforce maximum of 30 watched terms', () => {
    fixture.detectChanges();
    const initialTerms = Array.from({ length: MAX_WATCHED_TERMS }, (_, i) => `termino${i + 1}`);
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: initialTerms,
      showAlertsOnScreen: true,
    });

    component.termControl.setValue('termino31');
    expect(component.addTerm()).toBe(false);

    expect(component.watchedTerms().length).toBe(MAX_WATCHED_TERMS);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:MaxTermsReached');
    expect(serviceMock.updateMyPreferences).not.toHaveBeenCalled();
  });

  it('should enforce maximum serialized length of 1024 characters in addTerm()', () => {
    fixture.detectChanges();
    // 15 términos de 64 chars + 14 separadores ';' = 974 caracteres
    const initialTerms = Array.from(
      { length: 15 },
      (_, i) => `t${String(i + 1).padStart(2, '0')}${'a'.repeat(61)}`,
    );
    expect(initialTerms.join(TERM_SEPARATOR).length).toBe(974);

    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: initialTerms,
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    // 974 + 1 (';') + 50 = 1025 (> 1024) -> debe bloquearse
    const overflowingTerm = `t16${'b'.repeat(47)}`;
    expect(overflowingTerm.length).toBe(50);
    component.termControl.setValue(overflowingTerm);
    expect(component.addTerm()).toBe(false);
    expect(component.watchedTerms().length).toBe(15);
    expect(component.clientValidationError()).toBe('::Preferences:Validation:MaxSerializedLength');
    expect(serviceMock.updateMyPreferences).not.toHaveBeenCalled();

    // 974 + 1 (';') + 49 = 1024 (límite exacto) -> debe aceptarse y auto-guardar
    const exactBoundaryTerm = `t16${'b'.repeat(46)}`;
    expect(exactBoundaryTerm.length).toBe(49);
    component.termControl.setValue(exactBoundaryTerm);
    expect(component.addTerm()).toBe(true);
    expect(component.watchedTerms().length).toBe(16);
    expect(component.watchedTerms().join(TERM_SEPARATOR).length).toBe(
      MAX_SERIALIZED_WATCHED_TERMS_LENGTH,
    );
    expect(component.clientValidationError()).toBeNull();
    expect(serviceMock.updateMyPreferences).toHaveBeenCalledTimes(1);
  });

  it('should auto-save when toggling showAlertsOnScreen switch', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    const savedDto: DietaryPreferenceDto = {
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: false,
      lastModificationTime: '2026-11-23T20:00:00Z',
    };
    serviceMock.updateMyPreferences.mockReturnValueOnce(of(savedDto));

    const switchEl = fixture.nativeElement.querySelector('#show-alerts-switch') as HTMLInputElement;
    expect(switchEl.checked).toBe(true);

    switchEl.checked = false;
    switchEl.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(serviceMock.updateMyPreferences).toHaveBeenCalledWith(
      { watchedTerms: ['gluten'], showAlertsOnScreen: false },
      { skipHandleError: true },
    );
    expect(component.showAlertsOnScreen()).toBe(false);
    expect(component.isSaving()).toBe(false);
    expect(component.saveSuccess()).toBe(true);
    expect(component.serverError()).toBeNull();
  });

  it('should show saving indicator and prevent duplicate requests while an auto-save is in flight', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    const save$ = new Subject<DietaryPreferenceDto>();
    serviceMock.updateMyPreferences.mockReturnValueOnce(save$.asObservable());

    component.termControl.setValue('Soja');
    expect(component.addTerm()).toBe(true);
    fixture.detectChanges();

    expect(component.isSaving()).toBe(true);
    expect(serviceMock.updateMyPreferences).toHaveBeenCalledTimes(1);

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.preferences-saving-status')?.textContent).toContain('::Preferences:Saving');
    const chipRemoveButtons = el.querySelectorAll<HTMLButtonElement>('.chip-remove-btn');
    expect(chipRemoveButtons.length).toBeGreaterThan(0);
    expect(chipRemoveButtons[0].classList.contains('btn-close-white')).toBe(true);
    expect(chipRemoveButtons[0].disabled).toBe(true);

    // Acciones concurrentes mientras isSaving() === true deben ser ignoradas
    component.termControl.setValue('Mani');
    expect(component.addTerm()).toBe(false);
    component.removeTerm('gluten');
    component.setShowAlertsOnScreen(false);
    expect(serviceMock.updateMyPreferences).toHaveBeenCalledTimes(1);

    save$.next({
      userId: 'user-1',
      watchedTerms: ['gluten', 'soja'],
      showAlertsOnScreen: true,
    });
    save$.complete();
    fixture.detectChanges();

    expect(component.isSaving()).toBe(false);
    expect(component.saveSuccess()).toBe(true);
    expect(el.querySelector('.preferences-saving-status')).toBeNull();
  });

  it('should rollback watchedTerms, viewStatus, and input value when addTerm auto-save fails', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: [],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    serviceMock.updateMyPreferences.mockReturnValueOnce(throwError(() => new Error('HTTP 500')));

    component.termControl.setValue('Soja');
    component.addTerm();
    fixture.detectChanges();

    expect(component.isSaving()).toBe(false);
    expect(component.saveSuccess()).toBe(false);
    expect(component.serverError()).toBe('::Preferences:SaveError');
    expect(component.watchedTerms()).toEqual([]);
    expect(component.viewStatus()).toBe('empty');
    expect(component.termControl.value).toBe('Soja');
  });

  it('should rollback removed term and viewStatus when removeTerm auto-save fails', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    serviceMock.updateMyPreferences.mockReturnValueOnce(throwError(() => new Error('HTTP 500')));

    component.removeTerm('gluten');
    fixture.detectChanges();

    expect(component.isSaving()).toBe(false);
    expect(component.saveSuccess()).toBe(false);
    expect(component.serverError()).toBe('::Preferences:SaveError');
    expect(component.watchedTerms()).toEqual(['gluten']);
    expect(component.viewStatus()).toBe('results');
  });

  it('should rollback showAlertsOnScreen when toggle auto-save fails', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: ['gluten'],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    serviceMock.updateMyPreferences.mockReturnValueOnce(throwError(() => new Error('HTTP 500')));

    const switchEl = fixture.nativeElement.querySelector('#show-alerts-switch') as HTMLInputElement;
    switchEl.checked = false;
    switchEl.dispatchEvent(new Event('change'));
    fixture.detectChanges();

    expect(component.isSaving()).toBe(false);
    expect(component.saveSuccess()).toBe(false);
    expect(component.serverError()).toBe('::Preferences:SaveError');
    expect(component.showAlertsOnScreen()).toBe(true);
    expect(switchEl.checked).toBe(true);
  });

  it('should prevent default native form submission, add term chip, and auto-save on submit', () => {
    fixture.detectChanges();
    getMyPreferencesSubject.next({
      userId: 'user-1',
      watchedTerms: [],
      showAlertsOnScreen: true,
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const input = el.querySelector<HTMLInputElement>('#watched-term-input');
    const form = el.querySelector<HTMLFormElement>('form');
    expect(input).not.toBeNull();
    expect(form).not.toBeNull();

    input!.value = 'Milk';
    input!.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const submitEvent = new Event('submit', { bubbles: true, cancelable: true });
    form!.dispatchEvent(submitEvent);
    fixture.detectChanges();

    expect(submitEvent.defaultPrevented).toBe(true);
    expect(serviceMock.updateMyPreferences).toHaveBeenCalledWith(
      { watchedTerms: ['milk'], showAlertsOnScreen: true },
      { skipHandleError: true },
    );
    expect(component.watchedTerms()).toEqual(['milk']);
    expect(component.termControl.value).toBe('');
    expect(component.viewStatus()).toBe('results');

    const chips = el.querySelectorAll('.watched-term-chip');
    expect(chips.length).toBe(1);
    expect(chips[0].textContent).toContain('milk');
  });

  describe('normalizeDietaryTerm', () => {
    it('should strip accents, semicolons, excess whitespace and lowercase text', () => {
      expect(normalizeDietaryTerm('  Maní;  Tostado ')).toBe('mani tostado');
      expect(normalizeDietaryTerm('LÁCTEOS')).toBe('lacteos');
      expect(normalizeDietaryTerm('   ')).toBe('');
    });
  });
});
