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
  let component: HomeComponent;
  let authServiceMock: {
    isAuthenticated: boolean;
    navigateToLogin: ReturnType<typeof vi.fn>;
  };

  beforeEach(async () => {
    authServiceMock = {
      isAuthenticated: false,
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
    component = fixture.componentInstance;
  });

  it('reports unauthenticated state and delegates login() to AuthService.navigateToLogin()', () => {
    fixture.detectChanges();

    expect(component.hasLoggedIn).toBe(false);
    component.login();
    expect(authServiceMock.navigateToLogin).toHaveBeenCalledTimes(1);
  });

  it('reports authenticated state when user is logged in', () => {
    authServiceMock.isAuthenticated = true;
    fixture.detectChanges();

    expect(component.hasLoggedIn).toBe(true);
  });
});
