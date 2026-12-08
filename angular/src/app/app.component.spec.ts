import { Component } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { DynamicLayoutComponent } from '@abp/ng.core';
import { LoaderBarComponent } from '@abp/ng.theme.shared';
import { AppComponent } from './app.component';

@Component({
  selector: 'abp-loader-bar',
  standalone: true,
  template: '<div class="stub-loader"></div>',
})
class StubLoaderBarComponent {}

@Component({
  selector: 'abp-dynamic-layout',
  standalone: true,
  template: '<main class="stub-layout"></main>',
})
class StubDynamicLayoutComponent {}

describe('AppComponent', () => {
  it('renders the root ABP loader bar and dynamic layout shell', async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
    })
      .overrideComponent(AppComponent, {
        remove: { imports: [LoaderBarComponent, DynamicLayoutComponent] },
        add: { imports: [StubLoaderBarComponent, StubDynamicLayoutComponent] },
      })
      .compileComponents();

    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('.stub-loader')).not.toBeNull();
    expect(el.querySelector('.stub-layout')).not.toBeNull();
  });
});
