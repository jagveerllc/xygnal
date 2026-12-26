/** The app and its stand-in for Accounts. Only a local, disposable stack. */
export const APP = local('APP', 'http://localhost:8080');
export const ACCOUNTS = local('ACCOUNTS', 'http://localhost:8081');

function local(name: string, fallback: string): string {
  const url = new URL(process.env[name] ?? fallback);
  if (url.hostname !== 'localhost' && url.hostname !== '127.0.0.1') throw new Error(`${name} must be a local test stack`);
  return url.origin;
}
