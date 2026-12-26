import { HttpTestingController } from '@angular/common/http/testing';
import { Type, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideTestApp } from '@jagveerllc/platform/testing';
import { Portfolio } from '@/portfolio';
import { ChannelPage } from './channel.page';
import { ExportPage } from './export.page';
import { PlanPage } from './plan.page';

async function open(page: Type<unknown>, kind = 'Personal') {
  TestBed.resetTestingModule();
  const limits = { products: 1, sources: 5, source_interval_hours: 24, contacts: 2500 };
  TestBed.configureTestingModule({
    providers: [
      provideTestApp(),
      {
        provide: Portfolio,
        useValue: {
          products: signal([{ isSample: false }, { isSample: true }]),
          base: () => '/api/workspaces/acme',
          workspace: {
            current: () => ({ name: 'Acme', kind, entitlements: { tier: 'free', limits } }),
            accountUrl: (key: string) => 'https://account.example.com/' + key,
          },
        },
      },
    ],
  });
  const fixture = TestBed.createComponent(page);
  const settle = async () => {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  };
  fixture.detectChanges();
  const element: HTMLElement = fixture.nativeElement;
  return { element, settle, http: TestBed.inject(HttpTestingController) };
}

describe('The settings of a workspace', () => {
  it('say in words what the plan includes, and how many products are used', async () => {
    const { element } = await open(PlanPage);
    const text = element.textContent!.replace(/\s+/g, ' ');
    expect(text).toContain('What the Free plan includes here.');
    expect(text).toMatch(/Products ?1 of 1/);
    expect(text).toMatch(/Connected sources ?5/);
    expect(text).toMatch(/Sources refresh ?Every 24 hours/);
    expect(text).toMatch(/Contacts ?2,500/);
    expect(text).toMatch(/Messages a month ?Unlimited/);
    expect(text).not.toContain('_');
    expect(element.querySelector('a')!.href).toBe('https://account.example.com/upgrade');
  });

  it('have a channel, and what it hears about', async () => {
    const news = async (kind: string) => {
      const { element, http, settle } = await open(ChannelPage, kind);
      http.expectOne('/api/workspaces/acme/channel').flush(null);
      await settle();
      return [...element.querySelectorAll('[data-testid^="channel-event-"]')].map((box) =>
        box.getAttribute('data-testid')!.replace('channel-event-', '')
      );
    };
    expect(await news('Personal')).toEqual(['match.found', 'match.deadline', 'source.stopped']);
    expect(await news('Team')).toContain('action.review');
  });

  it('have a copy of the work', async () => {
    const save = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined);
    const { element, http, settle } = await open(ExportPage);
    const button = element.querySelector('button')!;
    button.click();
    await settle();
    expect(button.textContent!.trim()).toBe('Preparing…');
    expect(button.disabled).toBe(true);
    http.expectOne('/api/workspaces/acme/export').flush(new Blob(['PK']), {
      headers: { 'Content-Disposition': 'attachment; filename=acme-2026-12-23.zip' },
    });
    await settle();
    expect(save.mock.contexts.map((a) => (a as HTMLAnchorElement).download)).toEqual([
      'acme-2026-12-23.zip',
    ]);
    expect(button.disabled).toBe(false);
    save.mockRestore();
  });
});
