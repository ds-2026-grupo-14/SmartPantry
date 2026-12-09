import { Pipe, PipeTransform } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AuthService, LocalizationPipe } from '@abp/ng.core';
import { HomeComponent } from './home.component';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined): string {
    return key ?? '';
  }
}

describe('HomeComponent', () => {
  let fixture: ComponentFixture<HomeComponent>;
  let authServiceMock: {
    isAuthenticated: boolean;
    navigateToLogin: ReturnType<typeof vi.fn>;
  };

  async function setup(isAuthenticated: boolean): Promise<HTMLElement> {
    authServiceMock = {
      isAuthenticated,
      navigateToLogin: vi.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [HomeComponent],
      providers: [
        provideRouter([]),
        { provide: AuthService, useValue: authServiceMock },
      ],
    })
      .overrideComponent(HomeComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .compileComponents();

    fixture = TestBed.createComponent(HomeComponent);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('should show login button and keep original hero sizing when unauthenticated', async () => {
    const el = await setup(false);

    expect(fixture.componentInstance.hasLoggedIn).toBe(false);

    const heroCard = el.querySelector<HTMLElement>('.hero-card');
    expect(heroCard).not.toBeNull();
    expect(heroCard?.classList.contains('hero-card--compact')).toBe(false);
    expect(heroCard?.classList.contains('p-4')).toBe(true);

    expect(heroCard?.querySelector('.hero-title')).not.toBeNull();
    expect(heroCard?.querySelector('.hero-subtitle')).not.toBeNull();
    expect(heroCard?.querySelector('a[href="/pantry"]')).toBeNull();

    const loginBtn = heroCard?.querySelector<HTMLButtonElement>('button');
    expect(loginBtn).not.toBeNull();
    expect(loginBtn?.textContent).toContain('AbpAccount::Login');

    loginBtn?.click();
    expect(authServiceMock.navigateToLogin).toHaveBeenCalledTimes(1);
  });

  it('should hide GoToPantry button in compact hero card while keeping it in lower cards when authenticated', async () => {
    const el = await setup(true);

    expect(fixture.componentInstance.hasLoggedIn).toBe(true);

    const heroCard = el.querySelector<HTMLElement>('.hero-card');
    expect(heroCard).not.toBeNull();
    expect(heroCard?.classList.contains('hero-card--compact')).toBe(true);
    expect(heroCard?.classList.contains('p-4')).toBe(false);

    expect(heroCard?.querySelector('button')).toBeNull();
    expect(heroCard?.querySelector('a[href="/pantry"]')).toBeNull();
    expect(heroCard?.textContent).not.toContain('::Home:GoToPantry');

    const lowerPantryLink = el.querySelector<HTMLAnchorElement>('.row.g-4 a[href="/pantry"]');
    expect(lowerPantryLink).not.toBeNull();
    expect(lowerPantryLink?.textContent).toContain('::Home:GoToPantry');
  });
});
