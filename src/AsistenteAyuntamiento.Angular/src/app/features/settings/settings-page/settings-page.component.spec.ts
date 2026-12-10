import { ComponentFixture, TestBed } from '@angular/core/testing';
import { FakeAuthSession, TEST_USER, provideTestDependencies, TEST_CLAIMS } from '../../../../testing/test-providers';
import { AuthSession } from '../../../core/auth/auth-session.service';
import { SettingsPageComponent } from './settings-page.component';

describe('SettingsPageComponent', () => {
  let fixture: ComponentFixture<SettingsPageComponent>;

  beforeEach(async () => {
    localStorage.clear();
    await TestBed.configureTestingModule({
      imports: [SettingsPageComponent],
      providers: provideTestDependencies(),
    }).compileComponents();

    fixture = TestBed.createComponent(SettingsPageComponent);
  });

  it('should create', () => {
    expect(fixture.componentInstance).toBeTruthy();
  });

  function tabsFor(roles: string[]): string[] {
    (TestBed.inject(AuthSession) as unknown as FakeAuthSession).user$.next({ ...TEST_USER, [TEST_CLAIMS.roles]: roles });
    fixture.detectChanges();
    return Array.from(fixture.nativeElement.querySelectorAll('[role="tab"]')).map(t => (t as HTMLElement).textContent!.trim());
  }

  it('shows the AI settings to organization admins and the scraper filters to platform admins', () => {
    expect(tabsFor(['admin-organizacion'])).toEqual(['Configuración de IA']);
    expect(tabsFor(['admin-plataforma'])).toEqual(['Filtros del Scraper']);
    expect(tabsFor(['admin-plataforma', 'admin-organizacion'])).toEqual(['Configuración de IA', 'Filtros del Scraper']);
  });
});
