/**
 * API origin. Without VITE_API_URL the app calls its own origin, which the dev server proxies to the
 * API (an absolute URL, because requests are built with the Request constructor).
 */
export const apiUrl = (
  import.meta.env.VITE_API_URL ?? (typeof window === 'undefined' ? '' : window.location.origin)
).replace(/\/+$/, '');
