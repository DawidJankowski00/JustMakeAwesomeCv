import { execFileSync, spawn, type ChildProcess } from 'node:child_process';
import { closeSync, mkdtempSync, openSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import { DatabaseSync } from 'node:sqlite';

const executable = (folder: string, name: string) =>
  path.join(folder, process.platform === 'win32' ? `${name}.exe` : name);

/** The account of the local edition, as the desktop app saves it at its start. */
const LOCAL_OWNER = 'Local:LOCAL|OWNER';

async function freePort(): Promise<number> {
  const server = createServer();
  await new Promise<void>((resolve) => server.listen(0, '127.0.0.1', resolve));
  const address = server.address();
  await new Promise((resolve) => server.close(resolve));
  if (address === null || typeof address === 'string') {
    throw new Error('No free port.');
  }

  return address.port;
}

async function stop(process: ChildProcess): Promise<void> {
  if (process.exitCode !== null || process.signalCode !== null) {
    return;
  }

  const ended = new Promise((resolve) => process.once('exit', resolve));
  process.kill();
  await ended;
}

/** The secret of the local clients; on Windows it is protected for the signed-in user (DPAPI). */
function readClientSecret(file: string): string {
  if (process.platform !== 'win32') {
    return readFileSync(file).toString('base64');
  }

  const script =
    'Add-Type -AssemblyName System.Security; [Convert]::ToBase64String([Security.Cryptography.ProtectedData]::Unprotect(' +
    '[IO.File]::ReadAllBytes($env:JMAC_KEY_FILE), $null, "CurrentUser"))';
  return execFileSync('powershell', ['-NoProfile', '-NonInteractive', '-Command', script], {
    env: { ...process.env, JMAC_KEY_FILE: file },
    encoding: 'utf8',
  }).trim();
}

/**
 * The published local API on a free port and a new data folder in the temporary folder, with what the
 * desktop app leaves there: its database, the address of the API and the user's permission for changes.
 */
export class PublishedApp {
  private readonly api: ChildProcess;
  private readonly clients: McpClient[] = [];

  private constructor(
    private readonly folder: string,
    readonly dataFolder: string,
    readonly url: string,
  ) {
    this.api = spawn(executable(path.join(folder, 'api'), 'Jmac.Api'), [], {
      cwd: path.join(folder, 'api'),
      env: {
        ...process.env,
        ASPNETCORE_ENVIRONMENT: 'Local',
        Local__DataDirectory: dataFolder,
        Local__Port: new URL(url).port,
      },
      stdio: 'ignore',
    });
  }

  /** `folder` has the published `api` and `mcp`. */
  static async start(folder: string): Promise<PublishedApp> {
    const data = mkdtempSync(path.join(tmpdir(), 'jmac-e2e-'));
    const app = new PublishedApp(folder, data, `http://127.0.0.1:${String(await freePort())}`);
    try {
      await app.waitUntilReady();
      writeFileSync(path.join(data, 'connection.json'), JSON.stringify({ apiBaseUrl: app.url }));
      await app.prepareDesktopData();
      return app;
    } catch (error) {
      await app.stop();
      throw error;
    }
  }

  readonly clientSecret = () =>
    readClientSecret(path.join(this.dataFolder, 'server', 'local-client.key'));

  /** The MCP server as a client starts it. */
  async connect(): Promise<McpClient> {
    const client = new McpClient(executable(path.join(this.folder, 'mcp'), 'Jmac.Mcp'), [
      '--data-dir',
      this.dataFolder,
    ]);
    this.clients.push(client);
    await client.initialize();
    return client;
  }

  async stop(): Promise<void> {
    await Promise.all(this.clients.map((client) => client.close()));
    await stop(this.api);
    rmSync(this.dataFolder, { recursive: true, force: true, maxRetries: 10, retryDelay: 200 });
  }

  private async waitUntilReady(): Promise<void> {
    const deadline = Date.now() + 40_000;
    while (Date.now() < deadline && this.api.exitCode === null) {
      const ready = await fetch(`${this.url}/health/live`).then(
        (answer) => answer.ok,
        () => false,
      );
      if (ready) {
        return;
      }

      await new Promise((resolve) => setTimeout(resolve, 200));
    }

    throw new Error(`The published API did not start (exit code ${String(this.api.exitCode)}).`);
  }

  private async prepareDesktopData(): Promise<void> {
    const file = path.join(this.dataFolder, 'jmac.db');
    closeSync(openSync(file, 'a'));
    // The server fills an empty database with the same migrations as the desktop app.
    const client = await this.connect();
    await client.close();
    const database = new DatabaseSync(file);
    const save = database.prepare('INSERT INTO "Settings" ("Key", "Value") VALUES (?, ?)');
    save.run('account.owner', LOCAL_OWNER);
    // Settings → Claude → "Let Claude make changes".
    save.run('mcp.writes', 'on');
    database.close();
  }
}

interface Answer {
  id?: number;
  result?: Record<string, unknown>;
  error?: { message: string };
}

/** A small MCP client over stdio: one JSON message in a line. */
export class McpClient {
  private readonly process: ChildProcess;
  private readonly waiting = new Map<
    number,
    { resolve: (answer: Record<string, unknown>) => void; reject: (error: Error) => void }
  >();
  private lastId = 0;

  constructor(command: string, args: string[]) {
    this.process = spawn(command, args, { stdio: ['pipe', 'pipe', 'ignore'] });
    const fail = (error: Error) => {
      for (const { reject } of this.waiting.values()) {
        reject(error);
      }

      this.waiting.clear();
    };
    this.process.once('error', fail);
    this.process.once('exit', (code) => {
      fail(new Error(`The MCP server ended (exit code ${String(code)}).`));
    });
    if (this.process.stdout) {
      createInterface({ input: this.process.stdout }).on('line', (line) => {
        const answer = JSON.parse(line) as Answer;
        const request = answer.id === undefined ? undefined : this.waiting.get(answer.id);
        if (answer.id === undefined || !request) {
          return;
        }

        this.waiting.delete(answer.id);
        if (answer.error) {
          request.reject(new Error(answer.error.message));
        } else {
          request.resolve(answer.result ?? {});
        }
      });
    }
  }

  async initialize(): Promise<void> {
    await this.request('initialize', {
      protocolVersion: '2025-06-18',
      capabilities: {},
      clientInfo: { name: 'playwright', version: '1' },
    });
    this.send({ method: 'notifications/initialized' });
  }

  /** Calls a tool and gives its structured answer; a refusal is an error with the tool's words. */
  async call<T>(name: string, args: Record<string, unknown>): Promise<T> {
    const result = await this.request('tools/call', { name, arguments: args });
    if (result.isError === true) {
      throw new Error(`${name}: ${JSON.stringify(result.content)}`);
    }

    return result.structuredContent as T;
  }

  close(): Promise<void> {
    return stop(this.process);
  }

  private request(method: string, params: unknown): Promise<Record<string, unknown>> {
    const id = ++this.lastId;
    return new Promise((resolve, reject) => {
      this.waiting.set(id, { resolve, reject });
      this.send({ id, method, params });
    });
  }

  private send(message: Record<string, unknown>): void {
    this.process.stdin?.write(`${JSON.stringify({ jsonrpc: '2.0', ...message })}\n`);
  }
}
