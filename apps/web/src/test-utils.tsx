import { createMemoryHistory, createRouter, RouterProvider } from '@tanstack/react-router';
import { render, screen } from '@testing-library/react';
import { routeTree } from './router';

/** Renders the app at `path` with an in-memory history and waits for the route to load. */
export async function renderApp(path: string): Promise<void> {
  const router = createRouter({
    routeTree,
    history: createMemoryHistory({ initialEntries: [path] }),
  });
  render(<RouterProvider router={router} />);
  // Routes are loaded lazily; the first import can be slow on a cold CI runner.
  await screen.findByRole('main', undefined, { timeout: 10_000 });
}
