// Which parts of the repository a pull request changes, so CI runs only the jobs that test them (Actions minutes are
// limited in a private repository). Prints `area=true|false` lines for $GITHUB_OUTPUT.
//
//   node changed-areas.mjs <base> <head>   the files changed between two commits
//   node changed-areas.mjs                 everything (a manual run)
//
// Every area runs when shared configuration or the workflows change.
import { execFileSync } from 'node:child_process';
import { pathToFileURL } from 'node:url';

const prettierChecked = /\.(json|ya?ml|m?js|cjs|ts|tsx|css|scss|html)$/;

export const areas = {
  // .NET build, unit and architecture tests, the OpenAPI document and the migrations.
  dotnet: [/^src\/(backend|desktop|mcp)\//, /^tests\//, /^packages\/api-client\/openapi\.json$/],
  // The MAUI app (it uses the desktop libraries, the MCP tools and the shared kernel).
  desktop: [/^src\/(desktop|mcp)\//, /^src\/backend\/Jmac\.SharedKernel\//],
  // The web workspace: lint, tests and builds, and Prettier for every file it checks.
  web: [/^apps\/web\//, /^packages\//, /^tests\/fixtures\//, prettierChecked],
  // The web app's browser tests (editor, accessibility, visual regression).
  browser: [/^apps\/web\//, /^packages\/(cv-engine|api-client)\//],
  extension: [/^apps\/extension\//, /^packages\/(offer-url|job-adapters)\//],
  infra: [/^infra\//],
  // Integration tests: the .NET projects, and the web app's render page the PDF renderer prints.
  integration: [
    /^src\/(backend|desktop|mcp)\//,
    /^tests\//,
    /^apps\/web\//,
    /^packages\/cv-engine\//,
  ],
  // The signed-in browser tests: the API and the web app together.
  account: [/^src\/backend\//, /^apps\/web\//, /^packages\//],
};

/** Changes to these run every area. */
export const everything = [
  /^\.github\//,
  /^(Directory\.(Build|Packages)\.props|global\.json|dotnet-tools\.json|JustMakeAwsomeCv\.slnx|\.editorconfig)$/,
  /^(package\.json|pnpm-lock\.yaml|pnpm-workspace\.yaml|turbo\.json|tsconfig\.base\.json|\.nvmrc|\.prettierrc.*|\.prettierignore)$/,
];

export function changedAreas(files) {
  const all =
    files === null || files.some((file) => everything.some((pattern) => pattern.test(file)));
  return Object.fromEntries(
    Object.entries(areas).map(([area, patterns]) => [
      area,
      all || files.some((file) => patterns.some((pattern) => pattern.test(file))),
    ]),
  );
}

if (process.argv[1] && import.meta.url === pathToFileURL(process.argv[1]).href) {
  const [base, head] = process.argv.slice(2);
  const files = base
    ? execFileSync('git', ['diff', '--name-only', base, head ?? 'HEAD'], { encoding: 'utf8' })
        .split('\n')
        .filter(Boolean)
    : null;
  if (files) {
    console.error(`Changed files:\n  ${files.join('\n  ') || '(none)'}`);
  }

  for (const [area, changed] of Object.entries(changedAreas(files))) {
    console.log(`${area}=${changed}`);
  }
}
