import { startApp } from '@jagveerllc/platform/start';
import { pages, routes } from './app/app.routes';

void startApp(() => ({ routes, pages }));
