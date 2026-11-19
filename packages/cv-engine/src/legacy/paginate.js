// Imported from CVMaker js/paginate.js (commit c2b6f3d) by scripts/import-cvmaker.mjs — do not edit by hand.
// Copyright (c) 2026 Dawid_Jankowski, MIT licence.
/* eslint-disable */
/* =========================================================
   Paginator: lays a rendered CV out onto explicit A4 pages.

   Why not let the browser break the page? With a sidebar next to a main column the browser
   fragments both as one box, so the sidebar gets cut mid-sentence and the two columns fight
   over where the break goes. Here every page is its own fixed-size sheet, and each *column*
   (any element holding `section.sec` children) is filled independently:

     - a section is split between entries; a heading never ends a page on its own;
     - a long entry is split between bullet points (never inside a sentence);
     - `data-pb` on an entry, or `breaks[sectionId]`, forces "start on a new page";
     - on continuation pages the page-1 chrome (header, photo) is dropped, while decoration
       and tinted sidebars/frames repeat.

   Public API:  CVPaginate.run(masterEl, { scale, breaks }) -> { pages: HTMLElement[] }
   `scale` < 1 lays the page out wider/taller (210mm/scale x 297mm/scale) so the caller can
   shrink it back to A4 with a CSS transform ("auto-fit").
   ========================================================= */

  const MM = 96 / 25.4;
  const MAX_PAGES = 12;
  const EPS = 0.6;

  const isSec = (el) => el.nodeType === 1 && el.matches("section.sec");
  const isDecor = (el) => el.tagName === "I"; // frame corners etc. — repeated on every page
  const isList = (el) => /^(UL|OL)$/.test(el.tagName);

  const hosts = new WeakMap();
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
  }

  /** Elements with at least one direct `section.sec` child (page columns). Document order. */
  function findContainers(root) {
    const out = [];
    for (const el of [root, ...root.querySelectorAll("*")]) {
      if (el.children.length && [...el.children].some(isSec)) out.push(el);
    }
    return out;
  }

  /** Bullets / paragraphs of an entry's description — the units a long entry may be split at. */
  function parts(root) {
    const rich = root.querySelector(".rich");
    if (!rich) return [];
    return [...rich.children].flatMap((ch) => (isList(ch) ? [...ch.children] : [ch]));
  }
  function removePart(p) {
    const parent = p.parentElement;
    p.remove();
    if (parent && isList(parent) && !parent.children.length) parent.remove();
  }

  function run(master, { scale = 1, breaks = {} } = {}) {
    const hostEl = getHost(master.ownerDocument);
    const wPx = (210 / scale) * MM;
    const hPx = (297 / scale) * MM;

    const prep = (el) => {
      el.removeAttribute("id");
      el.style.width = wPx + "px";
      el.style.height = hPx + "px";
      el.style.minHeight = hPx + "px";
      el.style.transform = "";
      return el;
    };

    const work = prep(master.cloneNode(true)); // its content gets consumed
    const pristine = prep(master.cloneNode(true)); // empty-able template for every page shell

    const containers = findContainers(work);
    const structural = (node, list) => list.some((c) => c !== node && node.contains(c));

    // Queue of units per column: sections and loose nodes (header, consent line, ...).
    const queues = containers.map((c) =>
      [...c.children]
        .filter((ch) => !isDecor(ch) && !structural(ch, containers))
        .map((el) => (isSec(el) ? { kind: "sec", el, id: el.dataset.sec, units: null, started: false } : { kind: "node", el }))
    );

    function makeShell(k) {
      const shell = pristine.cloneNode(true);
      const cs = findContainers(shell);
      const keep = new Set();
      cs.forEach((c) => {
        for (let n = c; n; n = n.parentElement) {
          keep.add(n);
          if (n === shell) break;
        }
      });
      cs.forEach((c) => {
        [...c.children].forEach((ch) => {
          if (!isDecor(ch) && !structural(ch, cs)) ch.remove();
        });
      });
      if (k > 0) {
        shell.classList.add("is-cont");
        // Page-1-only chrome: anything outside the columns that is not a wrapper around them.
        keep.forEach((n) => {
          if (cs.includes(n) && !cs.some((o) => o !== n && n.contains(o))) return;
          [...n.children].forEach((ch) => {
            if (!keep.has(ch) && !isDecor(ch)) ch.remove();
          });
        });
      }
      return { shell, cs };
    }

    const pages = [];
    const force = containers.map(() => false);
    let secCount = 0; // started (non-continuation) sections on previous pages, for CSS counters

    for (let pageIdx = 0; pageIdx < MAX_PAGES; pageIdx++) {
      const { shell, cs } = makeShell(pageIdx);
      shell.style.counterReset = `sec ${secCount}`;
      hostEl.appendChild(shell);
      const placedBy = cs.map(() => []);
      const limits = new Map();

      const limitOf = (c) => {
        if (!limits.has(c)) {
          let pad = 0;
          for (let n = c; n; n = n.parentElement) {
            const st = n.ownerDocument.defaultView.getComputedStyle(n);
            pad += parseFloat(st.paddingBottom) + parseFloat(st.borderBottomWidth);
            if (n === shell) break;
          }
          limits.set(c, shell.getBoundingClientRect().bottom - pad);
        }
        return limits.get(c);
      };
      const fits = (c, el) => el.getBoundingClientRect().bottom <= limitOf(c) + EPS;
      const anchorOf = (c) => [...c.children].find((ch) => structural(ch, cs)) || null;
      const insert = (c, el) => c.insertBefore(el, anchorOf(c));

      cs.forEach((c, i) => {
        const q = queues[i];
        const placed = placedBy[i];

        outer: while (q.length) {
          const d = q[0];

          if (d.kind === "node") {
            if (d.el.dataset.pb === "1" && placed.length) break;
            insert(c, d.el);
            if (fits(c, d.el) || (!placed.length && force[i])) {
              placed.push(d.el);
              q.shift();
              continue;
            }
            d.el.remove();
            break;
          }

          // ----- a section -----
          const body = d.el.querySelector(":scope > .sec-body");
          if (!d.units) {
            if (!body) d.units = [];
            else if (body.children.length === 1 && isList(body.children[0])) {
              d.listProto = body.children[0].cloneNode(false);
              d.units = [...body.children[0].children];
            } else {
              d.units = [...body.children];
            }
          }
          if (!d.started && placed.length && (breaks[d.id] || (d.units[0] && d.units[0].dataset.pb === "1"))) break;

          const frag = d.el.cloneNode(true);
          const fb = frag.querySelector(":scope > .sec-body");
          let unitHost = fb;
          if (fb) {
            fb.replaceChildren();
            if (d.listProto) {
              unitHost = d.listProto.cloneNode(false);
              fb.appendChild(unitHost);
            }
          }
          if (d.started) frag.classList.add("is-cont");
          insert(c, frag);

          let n = 0;
          let full = false;
          while (d.units.length) {
            const u = d.units[0];
            if (n && u.dataset.pb === "1") {
              full = true;
              break;
            }
            unitHost.appendChild(u);
            if (fits(c, frag)) {
              d.units.shift();
              n++;
              continue;
            }
            unitHost.removeChild(u);

            // Try to split a long entry between its bullet points.
            if (u.matches(".item")) {
              const total = parts(u).length;
              if (total >= 3) {
                const trial = u.cloneNode(true);
                unitHost.appendChild(trial);
                const tp = parts(trial);
                const tail = trial.querySelector(".stack");
                if (tail) tail.remove();
                let keep = total;
                let ok = false;
                while (keep > 2) {
                  keep--;
                  removePart(tp[keep]);
                  if (fits(c, frag)) {
                    ok = true;
                    break;
                  }
                }
                if (ok) {
                  const rest = u.cloneNode(true);
                  const rp = parts(rest);
                  for (let j = 0; j < keep; j++) removePart(rp[j]);
                  rest.removeAttribute("data-pb");
                  rest.classList.add("is-cont");
                  trial.classList.add("is-split");
                  d.units[0] = rest;
                  n++;
                  full = true;
                  break;
                }
                trial.remove();
              }
            }

            if (n === 0 && !placed.length && force[i]) {
              // Taller than a whole page for its column: place it anyway rather than loop forever.
              unitHost.appendChild(u);
              d.units.shift();
              n++;
              continue;
            }
            full = true;
            break;
          }

          if (n === 0) {
            frag.remove();
            break outer;
          }
          placed.push(frag);
          d.started = true;
          if (!d.units.length) {
            q.shift();
            continue;
          }
          frag.classList.add("has-more");
          break;
        }
      });

      cs.forEach((c, i) => {
        force[i] = !placedBy[i].length && queues[i].length > 0;
      });
      secCount += cs.reduce((sum, c) => sum + c.querySelectorAll(":scope > .sec:not(.is-cont)").length, 0);

      hostEl.removeChild(shell);
      pages.push(shell);
      if (!queues.some((q) => q.length)) break;
    }

    return { pages };
  }


export { run as paginate };
