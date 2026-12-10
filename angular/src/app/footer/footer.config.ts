import { DestroyRef, inject, provideAppInitializer } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { LocalizationService, ReplaceableComponentsService } from '@abp/ng.core';
import { eThemeLeptonXComponents } from '@abp/ng.theme.lepton-x';
import { LayoutService } from '@volo/ngx-lepton-x.core';
import { FooterComponent } from './footer.component';

function initFooter() {
  const replaceableComponents = inject(ReplaceableComponentsService);
  const localization = inject(LocalizationService);
  const layoutService = inject(LayoutService);
  const destroyRef = inject(DestroyRef);

  replaceableComponents.add({
    key: eThemeLeptonXComponents.Footer,
    component: FooterComponent,
  });

  // DynamicLayoutComponent recreates SideMenuApplicationLayoutComponent inside setTimeout(..., 0)
  // on every language switch, while LeptonX's IfReplaceableTemplateExistsDirective projects the
  // custom footer template in ngAfterViewInit. Re-emitting containerClass$ right after layout
  // recreation marks the OnPush SideMenuLayoutComponent dirty so it immediately swaps out the
  // default <lpx-footer> fallback for our localized FooterComponent.
  let refreshTimer: ReturnType<typeof setTimeout> | null = null;
  destroyRef.onDestroy(() => {
    if (refreshTimer !== null) {
      clearTimeout(refreshTimer);
      refreshTimer = null;
    }
  });

  localization.languageChange$.pipe(takeUntilDestroyed(destroyRef)).subscribe(() => {
    if (refreshTimer !== null) {
      clearTimeout(refreshTimer);
    }
    refreshTimer = setTimeout(() => {
      refreshTimer = null;
      const currentClasses = layoutService.store.state?.containerClass ?? [];
      layoutService.setClass([...currentClasses]);
    }, 50);
  });
}

export const FOOTER_PROVIDER = [
  provideAppInitializer(() => {
    initFooter();
  }),
];
