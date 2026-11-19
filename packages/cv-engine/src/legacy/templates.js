// Imported from CVMaker js/templates.js (commit c2b6f3d) by scripts/import-cvmaker.mjs — do not edit by hand.
// Copyright (c) 2026 Dawid_Jankowski, MIT licence.
/* eslint-disable */
/* =========================================================
   CV templates
   Each template is a function (data) => HTML string.
   Section titles come from I18N so the CV follows the UI language.
   ========================================================= */
export function createTemplates(t) {

  // ---------- helpers ----------
  const esc = (s) =>
    String(s ?? "")
      .replace(/&/g, "&amp;")
      .replace(/</g, "&lt;")
      .replace(/>/g, "&gt;")
      .replace(/"/g, "&quot;")
      .replace(/'/g, "&#39;");

  const has = (s) => String(s ?? "").trim().length > 0;

  const splitList = (s) =>
    String(s ?? "")
      .split(/[,\n]/)
      .map((x) => x.trim())
      .filter(Boolean);

  /** Turns multi-line text into paragraphs + bullet lists (lines starting with -, *, •). */
  function richText(text) {
    if (!has(text)) return "";
    const lines = String(text).split(/\r?\n/);
    let html = "";
    let inList = false;
    for (const raw of lines) {
      const line = raw.trim();
      const bullet = line.match(/^[-*•]\s*(.*)$/);
      if (bullet) {
        if (!inList) { html += "<ul>"; inList = true; }
        html += `<li>${esc(bullet[1])}</li>`;
      } else {
        if (inList) { html += "</ul>"; inList = false; }
        if (line) html += `<p>${esc(line)}</p>`;
      }
    }
    if (inList) html += "</ul>";
    return `<div class="rich">${html}</div>`;
  }

  const dateRange = (a, b) => {
    const parts = [a, b].filter(has).map(esc);
    return parts.join(" – ");
  };

  const toUrl = (s) => (/^https?:\/\//i.test(s) ? s : "https://" + s);

  /** "Jane van Doe" -> ["Jane van", "Doe"] */
  const splitName = (full) => {
    const n = String(full ?? "").trim() || t("cv.yourName");
    const i = n.lastIndexOf(" ");
    return i > 0 ? [n.slice(0, i), n.slice(i + 1)] : ["", n];
  };

  const ICONS = {
    email: '<path d="M4 6h16v12H4z"/><path d="M4 7l8 6 8-6"/>',
    phone: '<path d="M5 4h4l2 5-2.5 1.5a11 11 0 0 0 5 5L15 13l5 2v4a2 2 0 0 1-2 2A16 16 0 0 1 3 6a2 2 0 0 1 2-2"/>',
    location: '<path d="M12 21s-7-6.5-7-12a7 7 0 0 1 14 0c0 5.5-7 12-7 12z"/><circle cx="12" cy="9" r="2.5"/>',
    website: '<circle cx="12" cy="12" r="9"/><path d="M3 12h18M12 3a14 14 0 0 1 0 18M12 3a14 14 0 0 0 0 18"/>',
    linkedin: '<rect x="3" y="3" width="18" height="18" rx="3"/><path d="M8 10v7M8 7v.01M12 17v-4a2 2 0 0 1 4 0v4M12 10v7"/>',
    github: '<path d="M9 19c-4 1.5-4-2-6-2.5M15 22v-3.5c0-1 .1-1.4-.5-2 2.8-.3 5.5-1.4 5.5-6a4.6 4.6 0 0 0-1.3-3.2 4.2 4.2 0 0 0-.1-3.2s-1.1-.3-3.5 1.3a12 12 0 0 0-6.2 0C6.5 2.8 5.4 3.1 5.4 3.1a4.2 4.2 0 0 0-.1 3.2A4.6 4.6 0 0 0 4 9.5c0 4.6 2.7 5.7 5.5 6-.6.6-.6 1.2-.5 2V22"/>',
  };
  const icon = (name) =>
    `<svg class="ico" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">${ICONS[name]}</svg>`;

  function contacts(p) {
    const items = [];
    if (has(p.email)) items.push({ k: "email", t: p.email, href: "mailto:" + p.email });
    if (has(p.phone)) items.push({ k: "phone", t: p.phone, href: "tel:" + p.phone.replace(/\s+/g, "") });
    if (has(p.location)) items.push({ k: "location", t: p.location });
    if (has(p.website)) items.push({ k: "website", t: p.website, href: toUrl(p.website) });
    if (has(p.linkedin)) items.push({ k: "linkedin", t: p.linkedin, href: toUrl(p.linkedin) });
    if (has(p.github)) items.push({ k: "github", t: p.github, href: toUrl(p.github) });
    return items;
  }

  function contactList(p, { icons = true, labels = false, cls = "contacts" } = {}) {
    const items = contacts(p);
    if (!items.length) return "";
    return `<ul class="${cls}">${items
      .map((c) => {
        const text = c.href ? `<a href="${esc(c.href)}">${esc(c.t)}</a>` : esc(c.t);
        const label = labels ? `<span class="k">${esc(t("kv." + c.k))}</span>` : "";
        return `<li>${icons ? icon(c.k) : ""}${label}<span>${text}</span></li>`;
      })
      .join("")}</ul>`;
  }

  const LEVELS = { Native: 5, Fluent: 5, Advanced: 4, Intermediate: 3, Basic: 2, Beginner: 1 };
  const levelText = (level) => (has(level) ? t("level." + level, level) : "");
  const dots = (level) => {
    const n = LEVELS[level] ?? 0;
    if (!n) return "";
    return `<span class="dots">${[1, 2, 3, 4, 5]
      .map((i) => `<i class="${i <= n ? "on" : ""}"></i>`)
      .join("")}</span>`;
  };

  const photo = (p, cls = "photo") =>
    has(p.photo) ? `<div class="${cls}" style="background-image:url('${p.photo}')"></div>` : "";

  /** Logical section ids, used by the paginator (forced page breaks) — several titles map to one id. */
  const SEC_IDS = {
    "sec.summary": "summary", "sec.profile": "summary", "sec.about": "summary", "sec.aboutMe": "summary", "sec.execSummary": "summary",
    "sec.experience": "experience", "sec.proExperience": "experience",
    "sec.projects": "projects", "sec.pinned": "projects",
    "sec.skills": "skills", "sec.techSkills": "skills", "sec.coreSkills": "skills", "sec.techStack": "skills",
    "sec.education": "education", "sec.certifications": "certifications", "sec.languages": "languages",
    "sec.interests": "interests", "sec.contact": "contact", "sec.personal": "contact", "sec.additional": "additional",
  };
  const secId = (key) => SEC_IDS[key] || String(key).replace(/^sec\./, "");
  /** `data-pb` marks an entry the user wants to start on a new page. */
  const pbAttr = (x) => (x && x.pb ? ' data-pb="1"' : "");

  /** Section with a translated title (`key` is an I18N "sec.*" id). */
  const section = (key, body, cls = "") =>
    body ? `<section class="sec ${cls}" data-sec="${secId(key)}"><h3>${esc(t(key))}</h3><div class="sec-body">${body}</div></section>` : "";

  /** Awesome-CV style heading: first three letters highlighted. */
  const sectionHl = (key, body, cls = "") => {
    if (!body) return "";
    const title = t(key);
    return `<section class="sec ${cls}" data-sec="${secId(key)}"><h3><span><span class="hl">${esc(title.slice(0, 3))}</span>${esc(
      title.slice(3)
    )}</span></h3><div class="sec-body">${body}</div></section>`;
  };

  // ---------- section bodies ----------
  const nonEmpty = (arr, keys) =>
    (arr || []).filter((it) => keys.some((k) => has(it[k])));

  /** Tech stack chips shown under a job or project. The label is only visible in some templates. */
  const stack = (tech) => {
    const s = splitList(tech);
    return s.length
      ? `<div class="stack"><b class="stack-label">${esc(t("cv.tech"))}</b>${s.map((x) => `<span>${esc(x)}</span>`).join("")}</div>`
      : "";
  };

  /**
   * One dated entry (job, degree). Layouts:
   *  - "stack":    title + sub on the left, date on the right
   *  - "grid":     title | date  /  sub | location   (Jake's / Awesome-CV)
   *  - "timeline": date column + content on a vertical line
   *  - "aside":    date + location in a left column, content on the right
   */
  function entry(x, layout = "stack") {
    const date = dateRange(x.start, x.end);
    const subLine = [x.sub, x.loc].filter(has).map(esc).join(" · ");
    if (layout === "grid") {
      const second =
        has(x.sub) || has(x.loc)
          ? `<div class="item-head item-head-2"><div class="item-sub">${esc(x.sub)}</div><div class="item-loc">${esc(x.loc)}</div></div>`
          : "";
      return `<div class="item"${pbAttr(x)}>
        <div class="item-head"><div class="item-title">${esc(x.title)}</div><div class="item-date">${date}</div></div>
        ${second}${x.body}
      </div>`;
    }
    if (layout === "timeline") {
      return `<div class="item tl"${pbAttr(x)}>
        <div class="tl-date">${date}</div>
        <div class="tl-body">
          <div class="item-title">${esc(x.title)}</div>
          ${subLine ? `<div class="item-sub">${subLine}</div>` : ""}
          ${x.body}
        </div>
      </div>`;
    }
    if (layout === "aside") {
      return `<div class="item aside"${pbAttr(x)}>
        <div class="aside-meta">
          <div class="item-date">${date}</div>
          ${has(x.loc) ? `<div class="item-loc">${esc(x.loc)}</div>` : ""}
        </div>
        <div class="aside-body">
          <div class="item-title">${esc(x.title)}</div>
          ${has(x.sub) ? `<div class="item-sub">${esc(x.sub)}</div>` : ""}
          ${x.body}
        </div>
      </div>`;
    }
    return `<div class="item"${pbAttr(x)}>
      <div class="item-head">
        <div>
          <div class="item-title">${esc(x.title)}</div>
          ${subLine ? `<div class="item-sub">${subLine}</div>` : ""}
        </div>
        <div class="item-date">${date}</div>
      </div>
      ${x.body}
    </div>`;
  }

  function experienceBody(d, layout) {
    const items = nonEmpty(d.experience, ["role", "company", "description"]);
    if (!items.length) return "";
    return items
      .map((e) =>
        entry(
          { title: e.role, sub: e.company, loc: e.location, start: e.start, end: e.end, pb: e.pageBreak, body: richText(e.description) + stack(e.tech) },
          layout
        )
      )
      .join("");
  }

  function educationBody(d, layout) {
    const items = nonEmpty(d.education, ["degree", "school", "description"]);
    if (!items.length) return "";
    return items
      .map((e) =>
        entry({ title: e.degree, sub: e.school, loc: e.location, start: e.start, end: e.end, pb: e.pageBreak, body: richText(e.description) }, layout)
      )
      .join("");
  }

  function projectsBody(d) {
    const items = nonEmpty(d.projects, ["name", "description"]);
    if (!items.length) return "";
    return items
      .map(
        (p) => `<div class="item project"${pbAttr(p && { pb: p.pageBreak })}>
          <div class="item-head">
            <div class="item-title">${esc(p.name)}</div>
            ${has(p.link) ? `<a class="item-date item-link" href="${esc(toUrl(p.link))}">${esc(p.link)}</a>` : ""}
          </div>
          ${richText(p.description)}
          ${stack(p.tech)}
        </div>`
      )
      .join("");
  }

  function certsBody(d) {
    const items = nonEmpty(d.certifications, ["name"]);
    if (!items.length) return "";
    return `<ul class="simple">${items
      .map(
        (c) =>
          `<li${pbAttr({ pb: c.pageBreak })}><strong>${esc(c.name)}</strong>${has(c.issuer) ? ` — ${esc(c.issuer)}` : ""}${
            has(c.date) ? ` <span class="muted">(${esc(c.date)})</span>` : ""
          }</li>`
      )
      .join("")}</ul>`;
  }

  /**
   * Skills can be a flat comma list, or grouped one per line:
   *   Languages: TypeScript, Go
   *   Cloud: AWS, Docker
   */
  function skillGroups(text) {
    const lines = String(text ?? "").split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
    const re = /^([^:,]{1,40}):\s*(.*)$/;
    if (!lines.some((l) => re.test(l))) {
      const items = splitList(text);
      return items.length ? [{ name: "", items }] : [];
    }
    return lines
      .map((l) => {
        const m = l.match(re);
        return m ? { name: m[1].trim(), items: splitList(m[2]) } : { name: "", items: splitList(l) };
      })
      .filter((g) => g.items.length);
  }

  function skillsBody(d, style = "tags") {
    const groups = skillGroups(d.skills);
    if (!groups.length) return "";
    const tags = (items) => `<div class="tags">${items.map((x) => `<span>${esc(x)}</span>`).join("")}</div>`;
    const label = (g) => (g.name ? `<div class="skill-label">${esc(g.name)}</div>` : "");
    switch (style) {
      case "inline":
        return groups
          .map(
            (g) =>
              `<p class="skill-line">${g.name ? `<strong>${esc(g.name)}:</strong> ` : ""}<span>${g.items
                .map(esc)
                .join(g.name ? ", " : " · ")}</span></p>`
          )
          .join("");
      case "list":
        if (groups.length === 1 && !groups[0].name)
          return `<ul class="simple">${groups[0].items.map((x) => `<li>${esc(x)}</li>`).join("")}</ul>`;
        return `<ul class="simple">${groups
          .map((g) => `<li>${g.name ? `<strong>${esc(g.name)}:</strong> ` : ""}${g.items.map(esc).join(", ")}</li>`)
          .join("")}</ul>`;
      case "stacked":
        return groups
          .map((g) => `<div class="skill-group">${label(g)}<p class="skill-items">${g.items.map(esc).join(" · ")}</p></div>`)
          .join("");
      default:
        return groups.map((g) => `<div class="skill-group">${label(g)}${tags(g.items)}</div>`).join("");
    }
  }

  function languagesBody(d, style = "dots") {
    const items = nonEmpty(d.languages, ["name"]);
    if (!items.length) return "";
    if (style === "inline")
      return `<p class="inline-list">${items
        .map((l) => `${esc(l.name)}${has(l.level) ? ` <span class="muted">(${esc(levelText(l.level))})</span>` : ""}`)
        .join(" · ")}</p>`;
    if (style === "bars")
      return `<ul class="langs bars">${items
        .map(
          (l) => `<li>
            <div class="lang-row"><span>${esc(l.name)}</span><span class="muted">${esc(levelText(l.level))}</span></div>
            ${LEVELS[l.level] ? `<span class="bar"><i style="width:${LEVELS[l.level] * 20}%"></i></span>` : ""}
          </li>`
        )
        .join("")}</ul>`;
    return `<ul class="langs">${items
      .map(
        (l) =>
          `<li><span>${esc(l.name)}</span>${
            style === "dots" ? dots(l.level) : `<span class="muted">${esc(levelText(l.level))}</span>`
          }</li>`
      )
      .join("")}</ul>`;
  }

  function interestsBody(d, style = "inline") {
    const s = splitList(d.interests);
    if (!s.length) return "";
    if (style === "tags") return `<div class="tags">${s.map((x) => `<span>${esc(x)}</span>`).join("")}</div>`;
    return `<p class="inline-list">${s.map(esc).join(" · ")}</p>`;
  }

  const summaryBody = (d) => (has(d.summary) ? richText(d.summary) : "");

  const nameBlock = (p) => `
    <h1 class="name">${esc(p.fullName) || esc(t("cv.yourName"))}</h1>
    ${has(p.title) ? `<div class="title">${esc(p.title)}</div>` : ""}`;

  /** "Anna Maria Kowalska" -> "AK" */
  const initials = (full) => {
    const w = String(full ?? "").trim().split(/\s+/).filter(Boolean);
    if (!w.length) return "CV";
    return (w[0][0] + (w.length > 1 ? w[w.length - 1][0] : "")).toUpperCase();
  };

  /** "Tech Skills" -> "techSkills" (used by the Editor template). */
  const camel = (s) =>
    String(s)
      .split(/\s+/)
      .filter(Boolean)
      .map((w, i) => (i ? w[0].toUpperCase() + w.slice(1) : w.toLowerCase()))
      .join("");

  /** "Additional information": disability certificate + free-text lines. */
  function additionalBody(d) {
    const x = d.extra || {};
    const lines = [];
    if (x.disability) lines.push(t("extra.dis." + (x.disabilityDegree || "none")));
    for (const l of String(x.other || "").split(/\r?\n/)) if (has(l)) lines.push(l.trim().replace(/^[-*•]\s*/, ""));
    return lines.length ? `<ul class="simple">${lines.map((l) => `<li>${esc(l)}</li>`).join("")}</ul>` : "";
  }

  /** Name with a light first name and bold last name. */
  const splitNameBlock = (p, sep = " ") => {
    const [first, last] = splitName(p.fullName);
    return `<h1 class="name">${first ? `<span class="first">${esc(first)}</span>${sep}` : ""}<span class="last">${esc(last)}</span></h1>
      ${has(p.title) ? `<div class="title">${esc(p.title)}</div>` : ""}`;
  };

  // ---------- templates ----------
  // Developer-focused templates first; `badge` is shown in the picker.
  // `label` / `desc` are the English texts; Polish ones live in i18n.js ("tpl.<id>.label/desc").
  const templates = {
    awesome: {
      label: "Awesome",
      badge: "Dev",
      desc: "Inspired by Awesome-CV: centred header, highlighted section titles, crisp one-column layout.",
      thumb:
        '<i style="left:28%;top:7%;width:44%;height:7%"></i><i class="a" style="left:36%;top:17%;width:28%;height:3%"></i><i class="a" style="left:8%;top:28%;width:12%;height:4%"></i><i style="left:22%;top:29.5%;width:70%;height:1%"></i><i style="left:8%;top:38%;width:84%;height:4%"></i><i style="left:8%;top:46%;width:70%;height:4%"></i><i class="a" style="left:8%;top:58%;width:12%;height:4%"></i><i style="left:22%;top:59.5%;width:70%;height:1%"></i><i style="left:8%;top:68%;width:84%;height:4%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${splitNameBlock(p)}
          ${contactList(p, { cls: "contacts inline" })}
        </header>
        ${sectionHl("sec.summary", summaryBody(d))}
        ${sectionHl("sec.experience", experienceBody(d, "grid"))}
        ${sectionHl("sec.projects", projectsBody(d))}
        ${sectionHl("sec.skills", skillsBody(d, "inline"), "skills")}
        ${sectionHl("sec.education", educationBody(d, "grid"))}
        ${sectionHl("sec.certifications", certsBody(d))}
        ${sectionHl("sec.languages", languagesBody(d, "inline"))}
        ${sectionHl("sec.interests", interestsBody(d))}`;
      },
    },

    ats: {
      label: "ATS Clean",
      badge: "ATS",
      desc: "Inspired by Jake's Resume, the r/cscareerquestions favourite. Single column, no graphics, parses cleanly in applicant tracking systems.",
      thumb:
        '<i style="left:30%;top:7%;width:40%;height:7%"></i><i style="left:20%;top:17%;width:60%;height:3%"></i><i style="left:8%;top:27%;width:30%;height:4%"></i><i class="a" style="left:8%;top:32%;width:84%;height:1.5%"></i><i style="left:8%;top:37%;width:55%;height:4%"></i><i style="left:76%;top:37%;width:16%;height:4%"></i><i style="left:12%;top:45%;width:80%;height:3%"></i><i style="left:12%;top:51%;width:76%;height:3%"></i><i style="left:8%;top:61%;width:30%;height:4%"></i><i class="a" style="left:8%;top:66%;width:84%;height:1.5%"></i><i style="left:12%;top:71%;width:80%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "grid"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.techSkills", skillsBody(d, "inline"))}
        ${section("sec.education", educationBody(d, "grid"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    terminal: {
      label: "Terminal",
      badge: "Dev",
      desc: "Code-editor look: dark shell header, monospace headings and tech-stack chips. Great for backend, DevOps and open-source folks.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:26%;background:#0d1117"></i><i class="a" style="left:7%;top:6%;width:22%;height:3%"></i><i style="left:7%;top:12%;width:46%;height:6%;background:#e6edf3"></i><i style="left:7%;top:34%;width:26%;height:4%"></i><i style="left:7%;top:42%;width:84%;height:3%"></i><i style="left:7%;top:48%;width:70%;height:3%"></i><i class="a" style="left:7%;top:54%;width:10%;height:3%"></i><i class="a" style="left:19%;top:54%;width:10%;height:3%"></i><i style="left:7%;top:64%;width:26%;height:4%"></i><i style="left:7%;top:72%;width:84%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        const user = (String(p.fullName || "me").trim().split(/\s+/)[0] || "me").toLowerCase();
        return `
        <header class="head">
          <div class="win"><i></i><i></i><i></i></div>
          <div class="prompt"><span class="pr-user">${esc(user)}@cv</span>:<span class="pr-path">~</span>$ whoami</div>
          <div class="head-main">
            <div>${nameBlock(p)}</div>
            ${photo(p)}
          </div>
          ${contactList(p, { icons: false, labels: true, cls: "contacts kv" })}
        </header>
        <div class="body">
          ${section("sec.about", summaryBody(d))}
          ${section("sec.skills", skillsBody(d, "tags"), "skills")}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.education", educationBody(d))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.languages", languagesBody(d, "inline"))}
          ${section("sec.interests", interestsBody(d))}
        </div>`;
      },
    },

    github: {
      label: "GitHub",
      badge: "Dev",
      desc: "Looks like a GitHub profile / README: markdown headings, tech badges and pinned repositories.",
      thumb:
        '<i style="left:8%;top:7%;width:16%;height:12%;border-radius:50%"></i><i style="left:30%;top:8%;width:40%;height:5%"></i><i style="left:30%;top:15%;width:30%;height:3%"></i><i style="left:8%;top:27%;width:30%;height:4%"></i><i style="left:8%;top:32%;width:84%;height:1%"></i><i class="a" style="left:8%;top:37%;width:12%;height:4%"></i><i style="left:22%;top:37%;width:12%;height:4%;background:#555"></i><i class="a" style="left:36%;top:37%;width:12%;height:4%"></i><i style="left:8%;top:47%;width:84%;height:3%"></i><i style="left:8%;top:53%;width:70%;height:3%"></i><i style="left:8%;top:66%;width:40%;height:16%;background:#fff;outline:1px solid #cfd4de"></i><i style="left:52%;top:66%;width:40%;height:16%;background:#fff;outline:1px solid #cfd4de"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
        </header>
        ${section("sec.about", summaryBody(d), "readme")}
        ${section("sec.techStack", skillsBody(d, "tags"), "skills")}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.pinned", projectsBody(d), "projects")}
        <div class="cols">
          <div>${section("sec.education", educationBody(d))}</div>
          <div>
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.languages", languagesBody(d, "inline"))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },

    slate: {
      label: "Slate",
      badge: "Dev",
      desc: "Dark slate sidebar with grouped tech stack and language bars, clean white main column. Modern product-company look.",
      thumb:
        '<i style="left:0;top:0;bottom:0;width:33%;background:#0f172a"></i><i class="a" style="left:7%;top:8%;width:18%;height:12%;border-radius:6px"></i><i style="left:7%;top:28%;width:20%;height:3%;background:#475569"></i><i style="left:7%;top:34%;width:16%;height:3%;background:#475569"></i><i class="a" style="left:7%;top:44%;width:10%;height:3%"></i><i style="left:40%;top:8%;width:46%;height:8%"></i><i class="a" style="left:40%;top:19%;width:10%;height:2%"></i><i style="left:40%;top:30%;width:52%;height:4%"></i><i style="left:40%;top:38%;width:46%;height:4%"></i><i style="left:40%;top:46%;width:52%;height:4%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <aside class="side">
          ${photo(p)}
          ${section("sec.contact", contactList(p))}
          ${section("sec.techStack", skillsBody(d, "tags"))}
          ${section("sec.languages", languagesBody(d, "bars"))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.interests", interestsBody(d))}
        </aside>
        <div class="main">
          <header class="head">${nameBlock(p)}</header>
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.education", educationBody(d))}
        </div>`;
      },
    },

    midnight: {
      label: "Midnight",
      badge: "Dev",
      desc: "Full dark theme with a gradient name. Best sent as a PDF rather than printed.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#0b1020;border-radius:0"></i><i class="a" style="left:8%;top:8%;width:50%;height:8%"></i><i style="left:8%;top:19%;width:30%;height:3%;background:#3b4766"></i><i class="a" style="left:8%;top:31%;width:18%;height:3%"></i><i style="left:8%;top:37%;width:84%;height:3%;background:#2a3550"></i><i style="left:8%;top:43%;width:70%;height:3%;background:#2a3550"></i><i class="a" style="left:8%;top:55%;width:18%;height:3%"></i><i style="left:8%;top:61%;width:84%;height:3%;background:#2a3550"></i><i style="left:8%;top:67%;width:64%;height:3%;background:#2a3550"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${photo(p)}
        </header>
        ${contactList(p, { cls: "contacts inline" })}
        ${section("sec.about", summaryBody(d))}
        ${section("sec.skills", skillsBody(d, "tags"), "skills")}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d), "projects")}
        <div class="cols">
          <div>${section("sec.education", educationBody(d))}</div>
          <div>
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.languages", languagesBody(d, "dots"))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },

    compact: {
      label: "Compact",
      badge: "Dev",
      desc: "Inspired by Deedy Resume: dense two-column layout that fits a lot of experience on one page.",
      thumb:
        '<i style="left:20%;top:6%;width:60%;height:8%"></i><i style="left:15%;top:17%;width:70%;height:2.5%"></i><i style="left:6%;top:27%;width:26%;height:4%"></i><i style="left:6%;top:34%;width:22%;height:3%"></i><i style="left:6%;top:40%;width:26%;height:3%"></i><i style="left:6%;top:50%;width:26%;height:4%"></i><i style="left:6%;top:57%;width:20%;height:3%"></i><i class="a" style="left:38%;top:27%;width:30%;height:4%"></i><i style="left:38%;top:34%;width:56%;height:3%"></i><i style="left:38%;top:40%;width:50%;height:3%"></i><i class="a" style="left:38%;top:50%;width:30%;height:4%"></i><i style="left:38%;top:57%;width:56%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${splitNameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        <div class="cols">
          <aside class="side">
            ${section("sec.education", educationBody(d))}
            ${section("sec.skills", skillsBody(d, "stacked"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
          <div class="main">
            ${section("sec.summary", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
        </div>`;
      },
    },

    timeline: {
      label: "Timeline",
      badge: "Dev",
      desc: "Career path on a vertical timeline, project cards and a two-column footer. Shows progression at a glance.",
      thumb:
        '<i class="a" style="left:0;top:0;width:100%;height:3%"></i><i style="left:8%;top:9%;width:46%;height:7%"></i><i class="a" style="left:8%;top:19%;width:26%;height:3%"></i><i style="left:8%;top:30%;width:14%;height:3%"></i><i class="a" style="left:27%;top:30%;width:2%;height:40%"></i><i style="left:33%;top:30%;width:58%;height:4%"></i><i style="left:33%;top:38%;width:50%;height:3%"></i><i style="left:8%;top:50%;width:14%;height:3%"></i><i style="left:33%;top:50%;width:58%;height:4%"></i><i style="left:33%;top:58%;width:50%;height:3%"></i><i style="left:8%;top:78%;width:40%;height:12%"></i><i style="left:52%;top:78%;width:40%;height:12%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${photo(p)}
        </header>
        ${contactList(p, { cls: "contacts inline strip" })}
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "timeline"))}
        ${section("sec.projects", projectsBody(d), "projects")}
        <div class="cols">
          <div>
            ${section("sec.skills", skillsBody(d, "tags"))}
            ${section("sec.languages", languagesBody(d, "dots"))}
          </div>
          <div>
            ${section("sec.education", educationBody(d))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },

    cards: {
      label: "Cards",
      desc: "Every section is a white card on a soft grey page — a modern, dashboard-like look.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#e9ecf1;border-radius:0"></i><i style="left:6%;top:5%;width:88%;height:16%;background:#fff"></i><i class="a" style="left:6%;top:5%;width:2%;height:16%"></i><i style="left:6%;top:25%;width:56%;height:32%;background:#fff"></i><i style="left:6%;top:61%;width:56%;height:32%;background:#fff"></i><i style="left:66%;top:25%;width:28%;height:22%;background:#fff"></i><i style="left:66%;top:51%;width:28%;height:20%;background:#fff"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.profile", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "tags"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.languages", languagesBody(d, "bars"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d, "tags"))}
          </aside>
        </div>`;
      },
    },

    swiss: {
      label: "Swiss",
      desc: "International Typographic Style: oversized bold name, heavy rules and an asymmetric grid.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:2.5%;background:#1d2433;border-radius:0"></i><i style="left:7%;top:8%;width:46%;height:9%;background:#1d2433"></i><i style="left:7%;top:19%;width:36%;height:9%;background:#1d2433"></i><i class="a" style="left:62%;top:10%;width:30%;height:3%"></i><i style="left:7%;top:36%;width:86%;height:1.2%;background:#1d2433"></i><i style="left:7%;top:40%;width:18%;height:3%"></i><i style="left:32%;top:40%;width:60%;height:3%"></i><i style="left:32%;top:46%;width:54%;height:3%"></i><i style="left:7%;top:58%;width:86%;height:1.2%;background:#1d2433"></i><i style="left:7%;top:62%;width:18%;height:3%"></i><i style="left:32%;top:62%;width:60%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div>${splitNameBlock(p, "<br>")}</div>
          ${contactList(p, { icons: false })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"))}
        ${section("sec.education", educationBody(d))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    elegant: {
      label: "Elegant",
      desc: "Serif headings, hairline rules and generous spacing. Suits lead and architect roles.",
      thumb:
        '<i style="left:26%;top:7%;width:48%;height:6%"></i><i style="left:36%;top:16%;width:28%;height:2.5%"></i><i class="a" style="left:10%;top:28%;width:28%;height:.8%"></i><i style="left:42%;top:26.5%;width:16%;height:3.5%"></i><i class="a" style="left:62%;top:28%;width:28%;height:.8%"></i><i style="left:10%;top:35%;width:80%;height:3%"></i><i style="left:10%;top:41%;width:72%;height:3%"></i><i class="a" style="left:10%;top:55%;width:28%;height:.8%"></i><i style="left:42%;top:53.5%;width:16%;height:3.5%"></i><i class="a" style="left:62%;top:55%;width:28%;height:.8%"></i><i style="left:10%;top:62%;width:80%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "grid"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"))}
        ${section("sec.education", educationBody(d, "grid"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    split: {
      label: "Split",
      desc: "Split header with a coloured contact block, and a softly tinted right-hand column.",
      thumb:
        '<i style="left:6%;top:6%;width:44%;height:7%"></i><i class="a" style="left:6%;top:15%;width:26%;height:3%"></i><i class="a" style="left:58%;top:0;width:42%;height:24%;border-radius:0"></i><i style="left:6%;top:32%;width:52%;height:4%"></i><i style="left:6%;top:40%;width:46%;height:4%"></i><i style="left:6%;top:48%;width:52%;height:4%"></i><i style="left:66%;top:24%;width:34%;height:76%;background:#e7ecf7;border-radius:0"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-left">
            ${photo(p)}
            <div>${nameBlock(p)}</div>
          </div>
          <div class="head-right">${contactList(p)}</div>
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.profile", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "tags"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.languages", languagesBody(d, "bars"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
        </div>`;
      },
    },

    nordic: {
      label: "Nordic",
      desc: "Calm Scandinavian minimalism: warm off-white page, light type, dates in a left column.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#f7f5f0;border-radius:0"></i><i style="left:8%;top:8%;width:12%;height:9%;border-radius:50%"></i><i style="left:24%;top:9%;width:40%;height:5%"></i><i class="a" style="left:24%;top:16%;width:22%;height:2%"></i><i style="left:8%;top:30%;width:14%;height:3%"></i><i style="left:28%;top:30%;width:62%;height:3%"></i><i style="left:28%;top:36%;width:54%;height:3%"></i><i style="left:8%;top:48%;width:14%;height:3%"></i><i style="left:28%;top:48%;width:62%;height:3%"></i><i style="left:28%;top:54%;width:50%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">${nameBlock(p)}</div>
          ${contactList(p, { icons: false })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "aside"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.education", educationBody(d, "aside"))}
        <div class="cols">
          <div>${section("sec.skills", skillsBody(d, "stacked"))}</div>
          <div>
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },

    blueprint: {
      label: "Blueprint",
      badge: "Dev",
      desc: "Engineering-drawing look: grid paper, numbered sections and dashed outlines.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#eef4ff;border-radius:0"></i><i class="a" style="left:7%;top:6%;width:86%;height:18%;background:transparent;outline:1px dashed var(--thumb-accent)"></i><i style="left:11%;top:10%;width:44%;height:6%;background:#1e3a5f"></i><i class="a" style="left:7%;top:31%;width:22%;height:3%"></i><i style="left:7%;top:37%;width:84%;height:3%"></i><i style="left:7%;top:43%;width:70%;height:3%"></i><i class="a" style="left:7%;top:54%;width:22%;height:3%"></i><i style="left:7%;top:60%;width:84%;height:3%"></i><i style="left:7%;top:66%;width:64%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${photo(p)}
        </header>
        ${contactList(p, { cls: "contacts inline" })}
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.techStack", skillsBody(d, "tags"), "skills")}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d))}
        <div class="cols">
          <div>${section("sec.education", educationBody(d))}</div>
          <div>
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.languages", languagesBody(d, "inline"))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },

    editor: {
      label: "Editor",
      badge: "Dev",
      desc: "Light code-editor theme: file tabs, line-number gutter and syntax-coloured headings.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:7%;background:#e8e8e8;border-radius:0"></i><i style="left:2%;top:1.5%;width:22%;height:5.5%;background:#fff"></i><i style="left:0;top:7%;width:12%;height:93%;background:#f3f3f3;border-radius:0"></i><i style="left:17%;top:13%;width:14%;height:3%;background:#af00db"></i><i style="left:33%;top:13%;width:24%;height:3%;background:#001080"></i><i style="left:21%;top:19%;width:50%;height:5%;background:#a31515"></i><i style="left:17%;top:33%;width:14%;height:3%;background:#af00db"></i><i style="left:33%;top:33%;width:26%;height:3%;background:#795e26"></i><i style="left:21%;top:39%;width:66%;height:3%"></i><i style="left:21%;top:45%;width:58%;height:3%"></i><i class="a" style="left:21%;top:51%;width:10%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        const fn = (key, body, cls = "") =>
          body
            ? `<section class="sec ${cls}" data-sec="${secId(key)}"><h3><span class="kw">function</span> <span class="fn">${esc(camel(t(key)))}</span>() {</h3><div class="sec-body">${body}</div><div class="code-close">}</div></section>`
            : "";
        const varName = camel(p.fullName || "developer").replace(/[^\p{L}\p{N}_$]/gu, "") || "developer";
        const file = (varName || "cv") + ".ts";
        return `
        <div class="tabs"><span class="tab active">${esc(file)}</span><span class="tab">README.md</span><span class="tab">package.json</span></div>
        <div class="body">
          <header class="head">
            ${photo(p)}
            <div class="code-line"><span class="kw">const</span> <span class="var">${esc(varName)}</span> = {</div>
            <div class="indent">
              <h1 class="name"><span class="key">name</span>: <span class="str">"${esc(p.fullName) || esc(t("cv.yourName"))}"</span>,</h1>
              ${has(p.title) ? `<div class="title"><span class="key">role</span>: <span class="str">"${esc(p.title)}"</span>,</div>` : ""}
              ${contactList(p, { icons: false, labels: true, cls: "contacts kv" })}
            </div>
            <div class="code-line">};</div>
          </header>
          ${fn("sec.summary", summaryBody(d))}
          ${fn("sec.experience", experienceBody(d))}
          ${fn("sec.projects", projectsBody(d))}
          ${fn("sec.techSkills", skillsBody(d, "inline"))}
          ${fn("sec.education", educationBody(d))}
          ${fn("sec.certifications", certsBody(d))}
          ${fn("sec.languages", languagesBody(d, "inline"))}
          ${fn("sec.interests", interestsBody(d))}
        </div>`;
      },
    },

    notebook: {
      label: "Notebook",
      badge: "Dev",
      desc: "Inspired by modern docs/wiki pages: cover band, page icon, property table and a callout summary.",
      thumb:
        '<i class="a" style="left:0;top:0;width:100%;height:14%;border-radius:0;opacity:.45"></i><i style="left:8%;top:9%;width:14%;height:11%;background:#fff;outline:1px solid #cfd4de"></i><i style="left:8%;top:24%;width:50%;height:6%"></i><i style="left:8%;top:34%;width:16%;height:2.5%"></i><i style="left:28%;top:34%;width:34%;height:2.5%"></i><i style="left:8%;top:39%;width:16%;height:2.5%"></i><i style="left:28%;top:39%;width:30%;height:2.5%"></i><i style="left:8%;top:46%;width:84%;height:9%;background:#ecebe7"></i><i style="left:8%;top:61%;width:30%;height:4%"></i><i style="left:8%;top:68%;width:84%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <div class="cover"></div>
        <div class="body">
          <div class="page-icon">${has(p.photo) ? photo(p) : `<div class="mono">${esc(initials(p.fullName))}</div>`}</div>
          <h1 class="name">${esc(p.fullName) || esc(t("cv.yourName"))}</h1>
          ${has(p.title) ? `<div class="title">${esc(p.title)}</div>` : ""}
          ${contactList(p, { icons: false, labels: true, cls: "contacts props" })}
          ${has(d.summary) ? `<div class="callout"><span class="callout-ico"></span>${summaryBody(d)}</div>` : ""}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.skills", skillsBody(d, "tags"), "skills")}
          ${section("sec.education", educationBody(d))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.languages", languagesBody(d, "inline"))}
          ${section("sec.interests", interestsBody(d))}
        </div>`;
      },
    },

    brutal: {
      label: "Brutal",
      badge: "Dev",
      desc: "Neo-brutalism: thick black borders, hard offset shadows and bold colour blocks. Impossible to overlook.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#fffdf5;border-radius:0"></i><i style="left:9%;top:7%;width:84%;height:20%;background:#111"></i><i class="a" style="left:7%;top:5%;width:84%;height:20%;outline:2px solid #111"></i><i class="a" style="left:7%;top:34%;width:26%;height:5%;outline:2px solid #111"></i><i style="left:7%;top:44%;width:84%;height:3%"></i><i style="left:7%;top:50%;width:70%;height:3%"></i><i class="a" style="left:7%;top:60%;width:26%;height:5%;outline:2px solid #111"></i><i style="left:7%;top:70%;width:40%;height:16%;background:#fff;outline:2px solid #111"></i><i style="left:52%;top:70%;width:40%;height:16%;background:#fff;outline:2px solid #111"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
        </header>
        ${section("sec.aboutMe", summaryBody(d))}
        ${section("sec.skills", skillsBody(d, "tags"), "skills")}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d), "projects")}
        <div class="cols">
          <div>${section("sec.education", educationBody(d))}</div>
          <div>
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d, "tags"))}
          </div>
        </div>`;
      },
    },

    bento: {
      label: "Bento",
      desc: "Bento-grid tiles: coloured name tile, tinted skills tile and a dark education tile.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#eef0f3;border-radius:0"></i><i class="a" style="left:5%;top:4%;width:58%;height:18%"></i><i style="left:66%;top:4%;width:29%;height:18%;background:#fff"></i><i style="left:5%;top:25%;width:90%;height:9%;background:#fff"></i><i style="left:5%;top:37%;width:58%;height:58%;background:#fff"></i><i class="a" style="left:66%;top:37%;width:29%;height:22%;opacity:.35"></i><i style="left:66%;top:62%;width:29%;height:16%;background:#1d2433"></i><i style="left:66%;top:81%;width:29%;height:14%;background:#fff"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <div class="bento-top">
          <header class="head tile">
            ${photo(p)}
            <div>${nameBlock(p)}</div>
          </header>
          <div class="tile contact">${contactList(p)}</div>
        </div>
        ${has(d.summary) ? `<div class="tile summary">${summaryBody(d)}</div>` : ""}
        <div class="cols">
          <div class="main">
            ${section("sec.experience", experienceBody(d), "tile")}
            ${section("sec.projects", projectsBody(d), "tile")}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "tags"), "tile tint")}
            ${section("sec.education", educationBody(d), "tile dark")}
            ${section("sec.languages", languagesBody(d, "bars"), "tile")}
            ${section("sec.certifications", certsBody(d), "tile")}
            ${section("sec.interests", interestsBody(d, "tags"), "tile")}
          </aside>
        </div>`;
      },
    },

    corporate: {
      label: "Corporate",
      desc: "Conservative layout popular with banks and large enterprises: navy header, personal-details table and grey heading bars.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:16%;background:#1b2a41;border-radius:0"></i><i style="left:7%;top:5%;width:44%;height:6%;background:#fff"></i><i style="left:7%;top:22%;width:86%;height:4%;background:#e3e7ee"></i><i style="left:7%;top:29%;width:18%;height:2.5%"></i><i style="left:28%;top:29%;width:40%;height:2.5%"></i><i style="left:7%;top:34%;width:18%;height:2.5%"></i><i style="left:28%;top:34%;width:34%;height:2.5%"></i><i style="left:7%;top:42%;width:86%;height:4%;background:#e3e7ee"></i><i class="a" style="left:7%;top:42%;width:1.5%;height:4%"></i><i style="left:7%;top:50%;width:80%;height:3%"></i><i style="left:7%;top:56%;width:70%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${photo(p)}
        </header>
        <div class="body">
          ${section("sec.personal", contactList(p, { icons: false, labels: true, cls: "contacts props" }))}
          ${section("sec.summary", summaryBody(d))}
          ${section("sec.proExperience", experienceBody(d, "grid"))}
          ${section("sec.education", educationBody(d, "grid"))}
          ${section("sec.techSkills", skillsBody(d, "list"))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.languages", languagesBody(d, "text"))}
          ${section("sec.interests", interestsBody(d))}
        </div>`;
      },
    },

    magazine: {
      label: "Magazine",
      desc: "Editorial layout: oversized serif name, drop-cap summary and a ruled side column.",
      thumb:
        '<i class="a" style="left:7%;top:6%;width:26%;height:2.5%"></i><i style="left:7%;top:11%;width:70%;height:10%"></i><i style="left:7%;top:25%;width:86%;height:1.5%;background:#1d2433"></i><i class="a" style="left:7%;top:31%;width:8%;height:8%"></i><i style="left:17%;top:31%;width:46%;height:3%"></i><i style="left:17%;top:36%;width:46%;height:3%"></i><i style="left:7%;top:46%;width:56%;height:3%"></i><i style="left:7%;top:52%;width:50%;height:3%"></i><i style="left:68%;top:30%;width:.8%;height:62%;background:#cfd4de"></i><i style="left:72%;top:31%;width:20%;height:3%"></i><i style="left:72%;top:37%;width:18%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${has(p.title) ? `<div class="kicker">${esc(p.title)}</div>` : ""}
          <h1 class="name">${esc(p.fullName) || esc(t("cv.yourName"))}</h1>
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.profile", summaryBody(d), "lead")}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${photo(p)}
            ${section("sec.skills", skillsBody(d, "stacked"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
        </div>`;
      },
    },

    ribbon: {
      label: "Ribbon",
      desc: "Section titles as coloured ribbons sticking out of the left edge; centred header with photo.",
      thumb:
        '<i style="left:38%;top:5%;width:24%;height:14%;border-radius:50%"></i><i style="left:28%;top:22%;width:44%;height:5%"></i><i class="a" style="left:0;top:34%;width:34%;height:5%"></i><i style="left:9%;top:43%;width:82%;height:3%"></i><i style="left:9%;top:49%;width:70%;height:3%"></i><i class="a" style="left:0;top:59%;width:30%;height:5%"></i><i style="left:9%;top:68%;width:82%;height:3%"></i><i style="left:9%;top:74%;width:62%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          ${nameBlock(p)}
          ${contactList(p, { cls: "contacts inline" })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "tags"))}
        ${section("sec.education", educationBody(d))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    soft: {
      label: "Soft",
      desc: "Rounded, pastel and friendly: tinted header card and pill-shaped section titles. Nice for frontend / UI roles.",
      thumb:
        '<i class="a" style="left:5%;top:4%;width:90%;height:20%;opacity:.18;border-radius:8px"></i><i class="a" style="left:10%;top:8%;width:14%;height:11%;border-radius:50%"></i><i style="left:28%;top:9%;width:40%;height:5%"></i><i class="a" style="left:7%;top:31%;width:22%;height:4%;opacity:.35;border-radius:10px"></i><i style="left:7%;top:39%;width:56%;height:3%"></i><i style="left:7%;top:45%;width:50%;height:3%"></i><i class="a" style="left:69%;top:31%;width:18%;height:4%;opacity:.35;border-radius:10px"></i><i style="left:69%;top:39%;width:24%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.aboutMe", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "tags"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.languages", languagesBody(d, "dots"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d, "tags"))}
          </aside>
        </div>`;
      },
    },

    monogram: {
      label: "Monogram",
      desc: "Initials badge (or photo), a slim ruled left column for contact and skills, roomy main column.",
      thumb:
        '<i class="a" style="left:7%;top:6%;width:16%;height:12%"></i><i style="left:28%;top:7%;width:44%;height:6%"></i><i style="left:28%;top:15%;width:26%;height:3%"></i><i style="left:7%;top:28%;width:20%;height:3%"></i><i style="left:7%;top:34%;width:18%;height:3%"></i><i style="left:7%;top:40%;width:20%;height:3%"></i><i style="left:31%;top:26%;width:.8%;height:68%;background:#cfd4de"></i><i style="left:36%;top:28%;width:56%;height:3%"></i><i style="left:36%;top:34%;width:50%;height:3%"></i><i style="left:36%;top:40%;width:56%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${has(p.photo) ? photo(p) : `<div class="mono">${esc(initials(p.fullName))}</div>`}
          <div class="head-text">${nameBlock(p)}</div>
        </header>
        <div class="cols">
          <aside class="side">
            ${section("sec.contact", contactList(p))}
            ${section("sec.skills", skillsBody(d, "stacked"))}
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
          <div class="main">
            ${section("sec.profile", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
            ${section("sec.education", educationBody(d))}
          </div>
        </div>`;
      },
    },

    angle: {
      label: "Angle",
      desc: "Full-bleed coloured header with a diagonal edge and skewed accents. Dynamic and modern.",
      thumb:
        '<i class="a" style="left:0;top:0;width:100%;height:24%;border-radius:0;clip-path:polygon(0 0,100% 0,100% 70%,0 100%)"></i><i style="left:7%;top:6%;width:46%;height:6%;background:#fff"></i><i style="left:72%;top:8%;width:18%;height:14%;border-radius:50%;background:#fff"></i><i class="a" style="left:7%;top:32%;width:4%;height:3%"></i><i style="left:13%;top:32%;width:22%;height:3%"></i><i style="left:7%;top:39%;width:84%;height:3%"></i><i style="left:7%;top:45%;width:70%;height:3%"></i><i class="a" style="left:7%;top:56%;width:4%;height:3%"></i><i style="left:13%;top:56%;width:22%;height:3%"></i><i style="left:7%;top:63%;width:84%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
          ${photo(p)}
        </header>
        <div class="body">
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          <div class="cols">
            <div>
              ${section("sec.skills", skillsBody(d, "tags"))}
              ${section("sec.languages", languagesBody(d, "dots"))}
            </div>
            <div>
              ${section("sec.education", educationBody(d))}
              ${section("sec.certifications", certsBody(d))}
              ${section("sec.interests", interestsBody(d))}
            </div>
          </div>
        </div>`;
      },
    },

    column: {
      label: "Column",
      desc: "Monochrome two-column layout split by a hairline; colour only on dates and links. Calm and very readable.",
      thumb:
        '<i style="left:7%;top:6%;width:48%;height:7%"></i><i class="a" style="left:7%;top:15%;width:12%;height:1.5%"></i><i style="left:7%;top:20%;width:70%;height:2.5%"></i><i style="left:7%;top:30%;width:56%;height:3%"></i><i style="left:7%;top:36%;width:50%;height:3%"></i><i style="left:7%;top:42%;width:56%;height:3%"></i><i style="left:67%;top:29%;width:.8%;height:64%;background:#1d2433"></i><i style="left:71%;top:30%;width:22%;height:3%"></i><i style="left:71%;top:36%;width:18%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.profile", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "stacked"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
        </div>`;
      },
    },

    aurora: {
      label: "Aurora",
      desc: "Soft aurora-gradient glow behind the header, gradient section titles and frosted chips.",
      thumb:
        '<i class="a" style="left:-10%;top:-10%;width:60%;height:34%;border-radius:50%;opacity:.35;filter:blur(4px)"></i><i style="left:45%;top:-8%;width:60%;height:30%;border-radius:50%;background:#a78bfa;opacity:.35;filter:blur(4px)"></i><i style="left:8%;top:9%;width:50%;height:7%"></i><i class="a" style="left:8%;top:19%;width:28%;height:3%"></i><i class="a" style="left:8%;top:34%;width:20%;height:3%"></i><i style="left:8%;top:40%;width:84%;height:3%"></i><i style="left:8%;top:46%;width:70%;height:3%"></i><i class="a" style="left:8%;top:57%;width:20%;height:3%"></i><i style="left:8%;top:63%;width:84%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
          ${photo(p)}
        </header>
        <div class="body">
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.skills", skillsBody(d, "tags"))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          <div class="cols">
            <div>${section("sec.education", educationBody(d))}</div>
            <div>
              ${section("sec.languages", languagesBody(d, "dots"))}
              ${section("sec.certifications", certsBody(d))}
              ${section("sec.interests", interestsBody(d))}
            </div>
          </div>
        </div>`;
      },
    },

    typewriter: {
      label: "Typewriter",
      desc: "Typed on paper: monospaced type, warm paper tone, dashed rules and an ink “CV” stamp.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:100%;background:#f7f1e3;border-radius:0"></i><i style="left:8%;top:8%;width:50%;height:6%;background:#333"></i><i class="a" style="left:72%;top:6%;width:18%;height:12%;background:transparent;outline:2px solid var(--thumb-accent);transform:rotate(-12deg)"></i><i style="left:8%;top:28%;width:30%;height:3%;background:#333"></i><i style="left:8%;top:33%;width:84%;height:.8%;background:#999"></i><i style="left:8%;top:38%;width:80%;height:3%"></i><i style="left:8%;top:44%;width:70%;height:3%"></i><i style="left:8%;top:56%;width:30%;height:3%;background:#333"></i><i style="left:8%;top:61%;width:84%;height:.8%;background:#999"></i><i style="left:8%;top:66%;width:80%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
          <div class="stamp">CV</div>
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "grid"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"))}
        ${section("sec.education", educationBody(d, "grid"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    moderncv: {
      label: "ModernCV",
      desc: "Inspired by the LaTeX moderncv “classic” style: dates in a left column, coloured rules beside section titles.",
      thumb:
        '<i style="left:8%;top:7%;width:46%;height:7%"></i><i style="left:8%;top:16%;width:30%;height:3%"></i><i style="left:66%;top:8%;width:26%;height:2.5%"></i><i style="left:66%;top:13%;width:22%;height:2.5%"></i><i class="a" style="left:8%;top:30%;width:20%;height:1.5%"></i><i class="a" style="left:32%;top:29%;width:24%;height:3.5%"></i><i style="left:12%;top:37%;width:16%;height:2.5%"></i><i style="left:32%;top:37%;width:60%;height:3%"></i><i style="left:32%;top:43%;width:52%;height:3%"></i><i class="a" style="left:8%;top:56%;width:20%;height:1.5%"></i><i class="a" style="left:32%;top:55%;width:22%;height:3.5%"></i><i style="left:12%;top:63%;width:16%;height:2.5%"></i><i style="left:32%;top:63%;width:60%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${splitNameBlock(p)}</div>
          ${contactList(p, { cls: "contacts" })}
          ${photo(p)}
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "aside"))}
        ${section("sec.education", educationBody(d, "aside"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.techSkills", skillsBody(d, "inline"), "skills")}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    frame: {
      label: "Frame",
      desc: "The whole page sits inside a fine coloured frame with corner marks; centred, balanced and formal.",
      thumb:
        '<i class="a" style="left:5%;top:4%;width:90%;height:92%;background:transparent;outline:1.5px solid var(--thumb-accent)"></i><i style="left:28%;top:10%;width:44%;height:6%"></i><i style="left:20%;top:19%;width:60%;height:2.5%"></i><i class="a" style="left:40%;top:29%;width:20%;height:3%"></i><i style="left:12%;top:36%;width:76%;height:3%"></i><i style="left:12%;top:42%;width:70%;height:3%"></i><i class="a" style="left:40%;top:54%;width:20%;height:3%"></i><i style="left:12%;top:61%;width:76%;height:3%"></i><i style="left:12%;top:67%;width:64%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <div class="body frame">
          <i class="corner tl"></i><i class="corner tr"></i><i class="corner bl"></i><i class="corner br"></i>
          <header class="head">
            ${photo(p)}
            ${nameBlock(p)}
            ${contactList(p, { icons: false, cls: "contacts inline" })}
          </header>
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          <div class="cols">
            <div>
              ${section("sec.skills", skillsBody(d, "stacked"))}
              ${section("sec.languages", languagesBody(d, "text"))}
            </div>
            <div>
              ${section("sec.education", educationBody(d))}
              ${section("sec.certifications", certsBody(d))}
              ${section("sec.interests", interestsBody(d))}
            </div>
          </div>
        </div>`;
      },
    },

    portrait: {
      label: "Portrait",
      desc: "Large edge-to-edge portrait photo (or initials) topping a light sidebar; name and contact underneath.",
      thumb:
        '<i style="left:0;top:0;bottom:0;width:36%;background:#eceff3;border-radius:0"></i><i class="a" style="left:0;top:0;width:36%;height:34%;border-radius:0"></i><i style="left:5%;top:38%;width:26%;height:5%"></i><i class="a" style="left:5%;top:45%;width:10%;height:1.5%"></i><i style="left:5%;top:52%;width:22%;height:2.5%"></i><i style="left:5%;top:57%;width:24%;height:2.5%"></i><i style="left:42%;top:8%;width:22%;height:3%"></i><i style="left:42%;top:14%;width:50%;height:3%"></i><i style="left:42%;top:20%;width:46%;height:3%"></i><i style="left:42%;top:32%;width:22%;height:3%"></i><i style="left:42%;top:38%;width:50%;height:3%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <aside class="side">
          ${has(p.photo) ? photo(p) : `<div class="mono">${esc(initials(p.fullName))}</div>`}
          <div class="side-inner">
            <header class="head">${nameBlock(p)}</header>
            ${section("sec.contact", contactList(p))}
            ${section("sec.skills", skillsBody(d, "stacked"))}
            ${section("sec.languages", languagesBody(d, "bars"))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </aside>
        <div class="main">
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.education", educationBody(d))}
          ${section("sec.certifications", certsBody(d))}
        </div>`;
      },
    },

    modern: {
      label: "Modern",
      desc: "Coloured sidebar with photo, contact and skills; spacious main column.",
      thumb:
        '<i class="a" style="left:0;top:0;bottom:0;width:32%"></i><i style="left:40%;top:10%;width:50%;height:8%"></i><i style="left:40%;top:26%;width:45%;height:5%"></i><i style="left:40%;top:38%;width:50%;height:5%"></i><i style="left:40%;top:50%;width:40%;height:5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <aside class="side">
          ${photo(p)}
          ${section("sec.contact", contactList(p))}
          ${section("sec.skills", skillsBody(d, "tags"))}
          ${section("sec.languages", languagesBody(d, "dots"))}
          ${section("sec.interests", interestsBody(d))}
        </aside>
        <div class="main">
          <header class="head">${nameBlock(p)}</header>
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.education", educationBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.certifications", certsBody(d))}
        </div>`;
      },
    },

    classic: {
      label: "Classic",
      desc: "Traditional centred header with ruled sections.",
      thumb:
        '<i style="left:30%;top:8%;width:40%;height:8%"></i><i class="a" style="left:10%;top:22%;width:80%;height:2%"></i><i style="left:10%;top:32%;width:80%;height:5%"></i><i style="left:10%;top:44%;width:70%;height:5%"></i><i class="a" style="left:10%;top:56%;width:80%;height:2%"></i><i style="left:10%;top:64%;width:75%;height:5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.proExperience", experienceBody(d))}
        ${section("sec.education", educationBody(d))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    minimal: {
      label: "Minimal",
      desc: "Lots of white space, section labels in a narrow left column.",
      thumb:
        '<i style="left:10%;top:8%;width:50%;height:9%"></i><i style="left:10%;top:28%;width:18%;height:4%"></i><i style="left:34%;top:28%;width:56%;height:4%"></i><i style="left:10%;top:42%;width:18%;height:4%"></i><i style="left:34%;top:42%;width:50%;height:4%"></i><i style="left:34%;top:52%;width:56%;height:4%"></i><i class="a" style="left:10%;top:20%;width:10%;height:2%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div>${nameBlock(p)}</div>
          ${contactList(p, { icons: false })}
        </header>
        ${section("sec.about", summaryBody(d))}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.education", educationBody(d))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    creative: {
      label: "Creative",
      desc: "Gradient header banner with photo; two columns below.",
      thumb:
        '<i class="a" style="left:0;top:0;width:100%;height:28%"></i><i style="left:8%;top:36%;width:55%;height:5%"></i><i style="left:8%;top:46%;width:50%;height:5%"></i><i style="left:8%;top:56%;width:55%;height:5%"></i><i style="left:70%;top:36%;width:22%;height:30%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">
            ${nameBlock(p)}
            ${contactList(p, { cls: "contacts inline" })}
          </div>
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.aboutMe", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
          </div>
          <aside class="side">
            ${section("sec.skills", skillsBody(d, "tags"))}
            ${section("sec.education", educationBody(d))}
            ${section("sec.languages", languagesBody(d, "dots"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d, "tags"))}
          </aside>
        </div>`;
      },
    },

    executive: {
      label: "Executive",
      desc: "Dark header band and grey sidebar. Suits lead and management roles.",
      thumb:
        '<i style="left:0;top:0;width:100%;height:22%;background:#2a3142"></i><i class="a" style="left:0;top:22%;width:100%;height:3%"></i><i style="left:6%;top:34%;width:56%;height:5%"></i><i style="left:6%;top:46%;width:50%;height:5%"></i><i style="left:6%;top:58%;width:56%;height:5%"></i><i style="left:68%;top:30%;width:32%;height:70%;background:#e7e9ee"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${photo(p)}
        </header>
        <div class="cols">
          <div class="main">
            ${section("sec.execSummary", summaryBody(d))}
            ${section("sec.experience", experienceBody(d))}
            ${section("sec.projects", projectsBody(d))}
            ${section("sec.education", educationBody(d))}
          </div>
          <aside class="side">
            ${section("sec.contact", contactList(p))}
            ${section("sec.coreSkills", skillsBody(d, "list"))}
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </aside>
        </div>`;
      },
    },

    // ---------- Compact styles: tuned to fit a content-heavy developer CV on 2 pages ----------

    dense: {
      label: "Dense",
      desc: "Compact single column: name and contact side by side, small-caps section rules, skills as a two-column table. Fits a lot on 2 pages.",
      thumb:
        '<i style="left:7%;top:6%;width:40%;height:6%"></i><i class="a" style="left:7%;top:14%;width:26%;height:2.5%"></i><i style="left:62%;top:6%;width:31%;height:2.5%"></i><i style="left:62%;top:10%;width:28%;height:2.5%"></i><i style="left:62%;top:14%;width:30%;height:2.5%"></i><i class="a" style="left:7%;top:24%;width:16%;height:2.5%"></i><i style="left:25%;top:25%;width:68%;height:.8%"></i><i style="left:7%;top:30%;width:86%;height:2.5%"></i><i style="left:7%;top:34%;width:80%;height:2.5%"></i><i class="a" style="left:7%;top:42%;width:16%;height:2.5%"></i><i style="left:25%;top:43%;width:68%;height:.8%"></i><i style="left:7%;top:48%;width:60%;height:2.5%"></i><i style="left:80%;top:48%;width:13%;height:2.5%"></i><i style="left:10%;top:52%;width:83%;height:2.5%"></i><i style="left:10%;top:56%;width:78%;height:2.5%"></i><i style="left:10%;top:60%;width:80%;height:2.5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          <div class="head-text">${nameBlock(p)}</div>
          ${contactList(p, { cls: "contacts" })}
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "grid"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.techSkills", skillsBody(d, "inline"), "skills")}
        ${section("sec.education", educationBody(d, "grid"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    rail: {
      label: "Rail",
      desc: "Full-width header, then a narrow tinted rail with contact, grouped skills, education and languages next to a wide main column for experience and projects.",
      thumb:
        '<i style="left:7%;top:6%;width:44%;height:6%"></i><i class="a" style="left:7%;top:14%;width:28%;height:2.5%"></i><i class="a" style="left:0;top:22%;width:100%;height:.8%"></i><i style="left:0;top:23%;width:30%;height:77%;background:#e9eef8;border-radius:0"></i><i style="left:4%;top:28%;width:20%;height:2.5%"></i><i style="left:4%;top:32%;width:22%;height:2%"></i><i style="left:4%;top:36%;width:18%;height:2%"></i><i style="left:4%;top:44%;width:20%;height:2.5%"></i><i style="left:4%;top:48%;width:22%;height:2%"></i><i style="left:36%;top:28%;width:24%;height:2.5%"></i><i style="left:36%;top:33%;width:57%;height:2.5%"></i><i style="left:36%;top:37%;width:52%;height:2.5%"></i><i style="left:36%;top:45%;width:24%;height:2.5%"></i><i style="left:36%;top:50%;width:57%;height:2.5%"></i><i style="left:36%;top:54%;width:50%;height:2.5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${photo(p)}
          <div class="head-text">${nameBlock(p)}</div>
        </header>
        <aside class="side">
          ${section("sec.contact", contactList(p))}
          ${section("sec.skills", skillsBody(d, "stacked"))}
          ${section("sec.education", educationBody(d))}
          ${section("sec.languages", languagesBody(d, "text"))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.interests", interestsBody(d))}
        </aside>
        <div class="main">
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
        </div>`;
      },
    },

    ledger: {
      label: "Ledger",
      desc: "Section titles in a narrow left gutter, content on the right, fine hairlines between sections. Calm, orderly and space-efficient.",
      thumb:
        '<i style="left:7%;top:6%;width:46%;height:7%"></i><i style="left:7%;top:15%;width:30%;height:2.5%"></i><i style="left:7%;top:20%;width:80%;height:2%"></i><i style="left:7%;top:26%;width:86%;height:.6%"></i><i class="a" style="left:7%;top:30%;width:15%;height:2.5%"></i><i style="left:27%;top:30%;width:66%;height:2.5%"></i><i style="left:27%;top:34%;width:60%;height:2.5%"></i><i style="left:7%;top:41%;width:86%;height:.6%"></i><i class="a" style="left:7%;top:45%;width:15%;height:2.5%"></i><i style="left:27%;top:45%;width:50%;height:2.5%"></i><i style="left:27%;top:49%;width:66%;height:2.5%"></i><i style="left:27%;top:53%;width:62%;height:2.5%"></i><i style="left:27%;top:57%;width:64%;height:2.5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, cls: "contacts inline" })}
        </header>
        ${section("sec.profile", summaryBody(d))}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.skills", skillsBody(d, "inline"), "skills")}
        ${section("sec.education", educationBody(d))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    kernel: {
      label: "Kernel",
      badge: "Dev",
      desc: "Developer README feel on a compact grid: monospace name and ## headings, key: value contact line, tech stacks in [brackets]. Fits 2 pages.",
      thumb:
        '<i style="left:7%;top:6%;width:44%;height:6%;background:#1f2937"></i><i class="a" style="left:7%;top:14%;width:30%;height:2.5%"></i><i style="left:7%;top:19%;width:86%;height:2%"></i><i class="a" style="left:7%;top:27%;width:5%;height:3%"></i><i style="left:13%;top:27%;width:22%;height:3%"></i><i style="left:7%;top:33%;width:86%;height:2.5%"></i><i style="left:7%;top:37%;width:78%;height:2.5%"></i><i class="a" style="left:7%;top:45%;width:5%;height:3%"></i><i style="left:13%;top:45%;width:26%;height:3%"></i><i style="left:7%;top:51%;width:60%;height:2.5%"></i><i style="left:10%;top:55%;width:80%;height:2.5%"></i><i class="a" style="left:10%;top:60%;width:40%;height:2%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { icons: false, labels: true, cls: "contacts inline" })}
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d, "grid"))}
        ${section("sec.projects", projectsBody(d))}
        ${section("sec.techStack", skillsBody(d, "inline"), "skills")}
        ${section("sec.education", educationBody(d, "grid"))}
        ${section("sec.certifications", certsBody(d))}
        ${section("sec.languages", languagesBody(d, "inline"))}
        ${section("sec.interests", interestsBody(d))}`;
      },
    },

    stripe: {
      label: "Stripe",
      desc: "A slim accent stripe down the left edge of every page, square section markers and date pills. Modern but still dense.",
      thumb:
        '<i class="a" style="left:0;top:0;bottom:0;width:4%;border-radius:0"></i><i style="left:11%;top:7%;width:46%;height:7%"></i><i class="a" style="left:11%;top:16%;width:28%;height:2.5%"></i><i style="left:11%;top:21%;width:80%;height:2%"></i><i class="a" style="left:11%;top:30%;width:3%;height:3%"></i><i style="left:16%;top:30%;width:22%;height:3%"></i><i style="left:11%;top:36%;width:56%;height:2.5%"></i><i class="a" style="left:78%;top:36%;width:14%;height:2.5%;opacity:.4"></i><i style="left:11%;top:40%;width:80%;height:2.5%"></i><i style="left:11%;top:44%;width:76%;height:2.5%"></i><i class="a" style="left:11%;top:53%;width:3%;height:3%"></i><i style="left:16%;top:53%;width:22%;height:3%"></i><i style="left:11%;top:59%;width:80%;height:2.5%"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <div class="body">
          <header class="head">
            <div class="head-text">${nameBlock(p)}</div>
            ${photo(p)}
          </header>
          ${contactList(p, { cls: "contacts inline" })}
          ${section("sec.profile", summaryBody(d))}
          ${section("sec.experience", experienceBody(d))}
          ${section("sec.projects", projectsBody(d))}
          ${section("sec.skills", skillsBody(d, "inline"), "skills")}
          ${section("sec.education", educationBody(d))}
          ${section("sec.certifications", certsBody(d))}
          ${section("sec.languages", languagesBody(d, "inline"))}
          ${section("sec.interests", interestsBody(d))}
        </div>`;
      },
    },

    duo: {
      label: "Duo",
      desc: "Centred header with a double rule; projects and skill groups laid out in two columns to save vertical space.",
      thumb:
        '<i style="left:28%;top:6%;width:44%;height:6%"></i><i class="a" style="left:36%;top:14%;width:28%;height:2.5%"></i><i class="a" style="left:7%;top:21%;width:86%;height:.8%"></i><i class="a" style="left:7%;top:22.5%;width:86%;height:.4%"></i><i style="left:7%;top:28%;width:20%;height:2.5%"></i><i style="left:7%;top:33%;width:86%;height:2.5%"></i><i style="left:7%;top:37%;width:80%;height:2.5%"></i><i style="left:7%;top:45%;width:20%;height:2.5%"></i><i style="left:7%;top:50%;width:41%;height:16%;background:#eef1f6"></i><i style="left:52%;top:50%;width:41%;height:16%;background:#eef1f6"></i><i style="left:7%;top:69%;width:41%;height:12%;background:#eef1f6"></i><i style="left:52%;top:69%;width:41%;height:12%;background:#eef1f6"></i>',
      render: (d) => {
        const p = d.personal;
        return `
        <header class="head">
          ${nameBlock(p)}
          ${contactList(p, { cls: "contacts inline" })}
        </header>
        ${section("sec.summary", summaryBody(d))}
        ${section("sec.experience", experienceBody(d))}
        ${section("sec.projects", projectsBody(d), "grid2")}
        ${section("sec.techSkills", skillsBody(d, "stacked"), "grid2 skills")}
        <div class="cols">
          <div>${section("sec.education", educationBody(d))}</div>
          <div>
            ${section("sec.languages", languagesBody(d, "text"))}
            ${section("sec.certifications", certsBody(d))}
            ${section("sec.interests", interestsBody(d))}
          </div>
        </div>`;
      },
    },
  };


  /** Pieces the app appends after a template's own content. */
  const parts = {
    additional: (d, id) => (id === "awesome" ? sectionHl : section)("sec.additional", additionalBody(d), "additional"),
  };

  return { templates, parts };
}
