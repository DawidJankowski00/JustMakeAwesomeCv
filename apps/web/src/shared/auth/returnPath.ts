/** Only same-site paths are accepted as the page to return to after sign-in (no open redirects). */
export function safeReturnPath(value: unknown): string {
  return typeof value === 'string' &&
    value.startsWith('/') &&
    !value.startsWith('//') &&
    !value.includes('\\') &&
    // Returning to the sign-in page itself would leave the user there after signing in.
    !/^\/signin(?:[?#/]|$)/.test(value)
    ? value
    : '/cvs';
}
