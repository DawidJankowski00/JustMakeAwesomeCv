// The extension APIs used in `serviceWorker.evaluate` callbacks (they run inside the extension).
declare const chrome: {
  storage: { session: { get: (keys: null) => Promise<Record<string, unknown>> } };
  action: { getBadgeText: (details: object) => Promise<string> };
};
