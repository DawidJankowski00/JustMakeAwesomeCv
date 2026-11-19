import { setupServer } from 'msw/node';

/** MSW server of the tests: each test adds the handlers it needs with `server.use()`. */
export const server = setupServer();
