import { startApp } from '@jagveer/platform/start';
import { pages, routes } from './app/app.routes';

void startApp(() => ({ routes, pages }));
