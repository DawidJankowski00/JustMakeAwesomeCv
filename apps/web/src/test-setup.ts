import '@testing-library/jest-dom/vitest';
import 'fake-indexeddb/auto';
import './i18n';

// jsdom does not implement scrolling; the router scrolls to the top on navigation.
window.scrollTo = () => undefined;

// jsdom has no layout observers or object URLs.
class ResizeObserverStub {
  observe(): void {
    // No layout in jsdom.
  }

  unobserve(): void {
    // No layout in jsdom.
  }

  disconnect(): void {
    // No layout in jsdom.
  }
}

window.ResizeObserver = ResizeObserverStub;
URL.createObjectURL = () => 'blob:test';
URL.revokeObjectURL = () => undefined;
