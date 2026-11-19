#!/usr/bin/env node
/**
 * Imports the rendering core of CVMaker (MIT licence, same author) into this package as ES modules.
 * The code is kept verbatim apart from the module wrapper, so the rendered CVs stay identical to the
 * original; the typed API lives in src/*.ts.
 *
 * Usage: node scripts/import-cvmaker.mjs <path-to-CVMaker> [<commit>]
 */
import fs from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const [source, commit = 'unknown'] = process.argv.slice(2);
if (!source) {
  console.error('Usage: node scripts/import-cvmaker.mjs <path-to-CVMaker> [<commit>]');
  process.exit(1);
}

const root = path.resolve(path.dirname(fileURLToPath(import.meta.url)), '..');
const read = (file) => fs.readFileSync(path.join(source, file), 'utf8').replace(/\r\n/g, '\n');
const write = (file, content) => {
  fs.writeFileSync(path.join(root, file), content);
  console.log(`wrote ${file}`);
};

const header = (file) =>
  `// Imported from CVMaker ${file} (commit ${commit}) by scripts/import-cvmaker.mjs — do not edit by hand.\n` +
  `// Copyright (c) 2026 Dawid_Jankowski, MIT licence.\n` +
  `/* eslint-disable */\n`;

/** Removes the `(function () { "use strict"; ... })();` wrapper and returns the body. */
function unwrap(code, file) {
  const start = code.indexOf('(function () {\n  "use strict";\n');
  const end = code.lastIndexOf('})();');
  if (start < 0 || end < 0) {
    throw new Error(`${file}: IIFE wrapper not found`);
  }

  return {
    before: code.slice(0, start),
    body: code.slice(start + '(function () {\n  "use strict";\n'.length, end),
  };
}

function replaceOnce(code, search, replacement, file) {
  if (!code.includes(search)) {
    throw new Error(`${file}: expected text not found: ${search}`);
  }

  return code.replace(search, replacement);
}

// templates.js -> factory taking the translator, returning templates and parts.
{
  const file = 'js/templates.js';
  const { before, body } = unwrap(read(file), file);
  let code = replaceOnce(
    body,
    '  const t = (key, fallback) => window.I18N.t(key, fallback);\n',
    '',
    file,
  );
  code = replaceOnce(code, '  window.CVTemplates = templates;\n', '', file);
  code = replaceOnce(code, '  window.CVParts = {', '  const parts = {', file);
  write(
    'src/legacy/templates.js',
    `${header(file)}${before}export function createTemplates(t) {${code}\n  return { templates, parts };\n}\n`,
  );
}

// paginate.js -> module; the measuring host and computed styles come from the master's document,
// so pagination works inside an iframe.
{
  const file = 'js/paginate.js';
  const { before, body } = unwrap(read(file), file);
  let code = replaceOnce(
    body,
    `  let host;
  function getHost() {
    if (!host) {
      host = document.createElement("div");
      host.className = "page-measure no-print";
      host.setAttribute("aria-hidden", "true");
      document.body.appendChild(host);
    }
    return host;
  }`,
    `  const hosts = new WeakMap();
  function getHost(doc) {
    let host = hosts.get(doc);
    if (!host || !host.isConnected) {
      host = doc.createElement("div");
      host.className = "page-measure no-print";
      host.setAttribute("aria-hidden", "true");
      doc.body.appendChild(host);
      hosts.set(doc, host);
    }
    return host;
  }`,
    file,
  );
  code = replaceOnce(
    code,
    '    const hostEl = getHost();',
    '    const hostEl = getHost(master.ownerDocument);',
    file,
  );
  code = replaceOnce(
    code,
    'const st = getComputedStyle(n);',
    'const st = n.ownerDocument.defaultView.getComputedStyle(n);',
    file,
  );
  code = replaceOnce(code, '  window.CVPaginate = { run };\n', '', file);
  write('src/legacy/paginate.js', `${header(file)}${before}${code}\nexport { run as paginate };\n`);
}

// i18n.js -> the dictionary only (translation functions are in src/i18n.ts).
{
  const file = 'js/i18n.js';
  const { before, body } = unwrap(read(file), file);
  const start = body.indexOf('  const dict = {');
  const end = body.indexOf('\n  };\n', start);
  if (start < 0 || end < 0) {
    throw new Error(`${file}: dictionary not found`);
  }

  const dict = body
    .slice(start, end + '\n  };\n'.length)
    .replace('  const dict = {', 'export const dict = {');
  write('src/legacy/i18n-dict.js', `${header(file)}${before}${dict}`);
}

// stacks.js -> exported array of presets.
{
  const file = 'js/stacks.js';
  const { before, body } = unwrap(read(file), file);
  const code = replaceOnce(body, '  window.CVStacks = [', '  export const stacks = [', file);
  write('src/legacy/stacks.js', `${header(file)}${before}${code}`);
}

// templates.css -> verbatim.
{
  const file = 'css/templates.css';
  write(
    'src/styles/templates.css',
    `/* Imported from CVMaker ${file} (commit ${commit}) by scripts/import-cvmaker.mjs — do not edit by hand. */\n${read(file)}`,
  );
}
