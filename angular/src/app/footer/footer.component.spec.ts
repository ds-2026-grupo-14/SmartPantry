import { Pipe, PipeTransform } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { LocalizationPipe } from '@abp/ng.core';
import { FooterComponent } from './footer.component';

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
});
