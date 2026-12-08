import { Pipe, PipeTransform } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { Subject } from 'rxjs';
import { LocalizationPipe, LocalizationService, ReplaceableComponentsService } from '@abp/ng.core';
import { eThemeLeptonXComponents } from '@abp/ng.theme.lepton-x';
import { LayoutService } from '@volo/ngx-lepton-x.core';
import { FooterComponent } from './footer.component';
import { FOOTER_PROVIDER } from './footer.config';

@Pipe({
  name: 'abpLocalization',
  standalone: true,
})
class MockLocalizationPipe implements PipeTransform {
  transform(key: string | null | undefined): string {
    return key ?? '';
  }
}

describe('FooterComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [FooterComponent],
    })
      .overrideComponent(FooterComponent, {
        remove: { imports: [LocalizationPipe] },
        add: { imports: [MockLocalizationPipe] },
      })
      .compileComponents();
  });

  it('should localize footer links and protect external links with rel="noopener noreferrer"', () => {
    const fixture = TestBed.createComponent(FooterComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const soloLinks = Array.from(el.querySelectorAll('.lpx-footbar-solo-links a')).map(a =>
      a.textContent?.trim(),
    );

    expect(soloLinks).toEqual(['::Footer:About', '::Footer:Privacy', '::Footer:Contact']);

    const externalLinks = Array.from(el.querySelectorAll<HTMLAnchorElement>('a[target="_blank"]'));
    expect(externalLinks.length).toBeGreaterThan(0);
    for (const link of externalLinks) {
      expect(link.getAttribute('rel')).toBe('noopener noreferrer');
    }
  });

  it('should prevent default navigation when clicking placeholder footer links', () => {
    const fixture = TestBed.createComponent(FooterComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const soloLinks = Array.from(el.querySelectorAll<HTMLAnchorElement>('.lpx-footbar-solo-links a'));
    expect(soloLinks.length).toBe(3);

    for (const link of soloLinks) {
      const event = new MouseEvent('click', { bubbles: true, cancelable: true });
      link.dispatchEvent(event);
      expect(event.defaultPrevented).toBe(true);
    }
  });

  it('FOOTER_PROVIDER should register FooterComponent, refresh layout on language change, and clean up timers on destroy', () => {
    vi.useFakeTimers();
    try {
      const languageChange$ = new Subject<string>();
      const replaceableComponentsMock = { add: vi.fn() };
      const layoutServiceMock = {
        store: { state: { containerClass: ['lpx-layout-custom'] } },
        setClass: vi.fn(),
      };

      TestBed.resetTestingModule();
      TestBed.configureTestingModule({
        providers: [
          ...FOOTER_PROVIDER,
          { provide: ReplaceableComponentsService, useValue: replaceableComponentsMock },
          { provide: LocalizationService, useValue: { languageChange$ } },
          { provide: LayoutService, useValue: layoutServiceMock },
        ],
      });

      // Trigger APP_INITIALIZER providers
      TestBed.inject(ReplaceableComponentsService);

      expect(replaceableComponentsMock.add).toHaveBeenCalledWith({
        key: eThemeLeptonXComponents.Footer,
        component: FooterComponent,
      });

      // Rapid back-to-back language changes debounce into one refresh
      languageChange$.next('en');
      languageChange$.next('es');
      vi.advanceTimersByTime(50);

      expect(layoutServiceMock.setClass).toHaveBeenCalledTimes(1);
      expect(layoutServiceMock.setClass).toHaveBeenCalledWith(['lpx-layout-custom']);

      // Pending timer is cancelled on destroy without firing again
      layoutServiceMock.setClass.mockClear();
      languageChange$.next('en');
      TestBed.resetTestingModule();
      vi.advanceTimersByTime(100);

      expect(layoutServiceMock.setClass).not.toHaveBeenCalled();
    } finally {
      vi.useRealTimers();
    }
  });
});
