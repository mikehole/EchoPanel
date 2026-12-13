# EchoPanel's own site Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Move the EchoPanel page from mikehole.com into `site/` in this repo and serve it at
`https://echopanel.mikehole.com/`, deployed by a GitHub workflow, with the old address redirecting.

**Architecture:** A small static Astro site in `site/`, built and uploaded to a Cloudflare Pages
project `echopanel` by `.github/workflows/site.yml`. The release workflow ignores the site. On
mikehole.com, the generated `_redirects` sends `/echopanel` to the new site and the page is removed.

**Tech Stack:** Astro ^7.3.5 + @astrojs/sitemap, Node 24 (`.nvmrc`), wrangler ^4.143.1 via
`cloudflare/wrangler-action@v3`, GitHub Actions.

**Spec:** `docs/superpowers/specs/2026-12-13-echopanel-site-design.md`

## Global Constraints

- The new site's address is exactly `https://echopanel.mikehole.com/`; Pages project name `echopanel`, branch `main`.
- Secrets: `CLOUDFLARE_API_TOKEN`, `CLOUDFLARE_ACCOUNT_ID` in mikehole/EchoPanel. The user creates and sets them; Claude never sees or prints them.
- A site change must never publish an app release: `release.yml`'s `paths-ignore` includes `site/**` and `.github/workflows/site.yml`.
- The page's words and look stay as on mikehole.com today (commit 30cdd9d of mikehole.com), apart from the layout around it.
- Pushes: EchoPanel main and mikehole.com main are pushed only when the user says so. Cloudflare dashboard steps are the user's.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. A screenshot, the reel or its poster 404s after the move from `/images/echopanel/` to `/images/`: the page must load every asset (check script, Task 2).
2. A push touching only `site/` starts the Release workflow anyway (wrong filter syntax): no release run may appear (Task 1 test; Task 4 checks `gh run list`).
3. `mikehole.com/echopanel/` and `/echopanel` (no slash) must both 301 to the new site, and the blog's other redirects keep working (Task 5 test).
4. Social previews: `og:image` and canonical must be absolute URLs on `echopanel.mikehole.com`, not mikehole.com (check script, Task 2).
5. Phones: no sideways scroll at 375 px and dark mode looks as before (Task 2 preview step).

---

### Task 1: The release workflow ignores the site

**Files:**
- Modify: `.github/workflows/release.yml` (the `paths-ignore` line)
- Modify: `.gitignore`: add `node_modules/`, `site/dist/`, `site/.astro/`. It goes in this commit because `.gitignore` isn't ignored by the release workflow: in Task 4's second push it would publish a release.

- [ ] **Step 1: Write the check** (scratchpad `check-release-ignore.ps1`): reads `release.yml`, finds the `paths-ignore:` line, and fails unless it contains both `'site/**'` and `'.github/workflows/site.yml'`.
- [ ] **Step 2: Run it.** Expected: FAIL (neither present).
- [ ] **Step 3:** `paths-ignore: ['docs/**', '**/*.md', '.claude/**', 'site/**', '.github/workflows/site.yml']`.
- [ ] **Step 4: Run it.** Expected: PASS. Also parse the YAML (`ConvertFrom-Yaml` if available, else python `yaml.safe_load` via `python -I`); expected: parses.
- [ ] **Step 5: Commit** `Releases: a change to the site doesn't publish a release [skip ci]`. It is pushed alone (Task 4), so the `[skip ci]` keeps this edit to `release.yml` from publishing a release.

### Task 2: The site in `site/`

**Files:**
- Create: `site/package.json` (name `echopanel-site`, private, type module; scripts `dev`, `build: astro build`, `preview`, `check: node scripts/check.mjs`; deps `astro ^7.3.5`, `@astrojs/sitemap ^3.7.4`; engines node `>=22.12.0`), `site/package-lock.json` (from `npm install`), `site/.nvmrc` (`24`)
- Create: `site/astro.config.mjs` (`site: 'https://echopanel.mikehole.com'`, `trailingSlash: 'ignore'`, sitemap integration)
- Create: `site/src/styles/global.css`: mikehole.com's `src/styles/global.css` `:root` variables (light and dark), base rules (`*`, `html`, `body`, `a`, `img`, `.wrap`) and header/footer rules; nothing for blog posts, code or lists the page doesn't use
- Create: `site/src/layouts/Site.astro`: props `{ title?: string; description: string; image?: string }`; `<title>` is `EchoPanel` alone (or `${title} · EchoPanel`); canonical, `og:*`, `twitter:*` as absolute URLs from `Astro.site`; `lang="en-GB"`; favicon `/favicon.svg`; header: brand **EchoPanel** → `/`, nav link **GitHub** → the repo; footer: `© <year> Mike Hole` linking to `https://mikehole.com/`, and **Releases** → the releases page
- Create: `site/src/pages/index.astro`: mikehole.com's `src/pages/echopanel.astro` at 30cdd9d, with only: `Base` → `Site`, `IMG = '/images'`, `title` dropped (the layout's default), the header comment updated
- Create: `site/public/images/*`: the nine files of mikehole.com's `public/images/echopanel/` (copied, not regenerated)
- Create: `site/public/favicon.svg`: a copy of `src/EchoPanel.Panel/Resources/AppIcon/appicon.svg` (check it renders as a tab icon; if it needs the foreground layer, combine with `appiconfg.svg`)
- Create: `site/reel/`: mikehole.com's `tools/echopanel-reel/` files, with every `../../public/images/echopanel/` path changed to `../public/images/`, and its README's first paragraph and commands pointing at `site/public/images/`
- Create: `site/scripts/check.mjs`
- Touch nothing outside `site/` (Task 4's push must change only `site/**`, the site workflow and docs)

**Interfaces:**
- Produces: `npm run build` → `site/dist/`; `npm run check` exits 0 only if `site/dist/` passes. Task 3's workflow runs both.

- [ ] **Step 1: Write `site/scripts/check.mjs`**, asserting on `site/dist/`:
  - `index.html` exists, contains `<title>EchoPanel</title>`, `rel="canonical" href="https://echopanel.mikehole.com/"`, and an `og:image` beginning `https://echopanel.mikehole.com/images/`
  - it links `https://github.com/mikehole/EchoPanel/releases/latest/download/EchoPanel-Companion-Setup.exe` and `.../EchoPanel-Show-arm.apk`
  - every `src`, `href` and `poster` value starting with `/` (not `//`) exists as a file in `dist/` (a path ending `/` means its `index.html`; strip `#…`)
  - no `mikehole.com/echopanel` and no `/images/echopanel/` anywhere in `dist/`
  - `sitemap-index.xml` exists
  Prints one line per failure and exits 1 on any.
- [ ] **Step 2:** `npm install` in `site/`, then `npm run check`. Expected: FAIL (no `dist/`).
- [ ] **Step 3:** Create the remaining files above.
- [ ] **Step 4:** `npm run build && npm run check` in `site/`. Expected: build completes, check prints nothing and exits 0.
- [ ] **Step 5: Preview** (`astro preview` via `.claude/launch.json`, removed afterwards): desktop and 375 px, light and dark. Expected: looks as on mikehole.com today apart from header and footer; reel plays; `document.documentElement.scrollWidth === innerWidth` at 375 px; no console errors.
- [ ] **Step 6: Commit** `Site: EchoPanel's page as a site of its own, in site/`.

### Task 3: The deploy workflow

**Files:**
- Create: `.github/workflows/site.yml`

- [ ] **Step 1:** Workflow `Site`: on push to `main` with `paths: ['site/**', '.github/workflows/site.yml']`, and `workflow_dispatch`; job `deploy` only if `github.ref == 'refs/heads/main'`; `ubuntu-latest`; permissions `contents: read`, `deployments: write`; concurrency group `site-deploy`, cancel in progress; steps: checkout, setup-node with `node-version-file: site/.nvmrc` and npm cache on `site/package-lock.json`, `npm ci`, `npm run build`, `npm run check` (all with `working-directory: site`), then `cloudflare/wrangler-action@v3` with the two secrets and `command: pages deploy site/dist --project-name=echopanel --branch=main`.
- [ ] **Step 2:** Parse it as in Task 1. Expected: parses; `on.push.paths` and the deploy command as above.
- [ ] **Step 3: Commit** `Site: deploy to Cloudflare Pages when site/ changes`.

### Task 4: Go live (checkpoints with the user)

- [ ] **Step 1: Ask the user** to do their part from the spec: create Pages project `echopanel` (Direct Upload), add custom domain `echopanel.mikehole.com`, create a token with Account → Cloudflare Pages → Edit, and set `CLOUDFLARE_API_TOKEN` and `CLOUDFLARE_ACCOUNT_ID` on mikehole/EchoPanel. Wait. Then `gh secret list` shows both names.
- [ ] **Step 2: Ask to push.** On yes: push Task 1's commit alone (`git push origin <task1-sha>:main`). Expected: `gh run list` shows no new run.
- [ ] **Step 3:** Push the rest (`git push origin HEAD:main`). Expected: a `Site` run starts and succeeds; **no** `Release` run for this push.
- [ ] **Step 4: Check live:** `https://echopanel.mikehole.com/` returns 200 with the page; each image, `reel.mp4` and `reel-poster.jpg` return 200; both download links resolve (200 after redirects).

### Task 5: mikehole.com forwards to the new site

**Repo:** `C:\src\mike-hole\mikehole.com`

**Files:**
- Modify: `scripts/gen-redirects.mjs`: add `'/echopanel    https://echopanel.mikehole.com/   301'` and `'/echopanel/*  https://echopanel.mikehole.com/   301'` to the fixed lines; and fix `root` to use `fileURLToPath(new URL('..', import.meta.url))` (on Windows `.pathname` gives `/C:/…`, which breaks `npm run build` locally)
- Modify: `src/layouts/Base.astro`: the menu's EchoPanel link → `https://echopanel.mikehole.com/` (no `aria-current`)
- Delete: `src/pages/echopanel.astro`, `public/images/echopanel/`, `tools/echopanel-reel/`

- [ ] **Step 1: Write the check** (scratchpad `check-blog.ps1`) on mikehole.com's `dist/`: `_redirects` has both `/echopanel` rules; `dist/echopanel/` doesn't exist; `dist/index.html` links `https://echopanel.mikehole.com/`; `_redirects` still has `/feed` and at least one `/blog/` rule.
- [ ] **Step 2:** `npm run build` then the check. Expected: the build fails today on Windows (the path bug) — that is the first failure; after fixing `root` only, the check fails on the missing rules.
- [ ] **Step 3:** The remaining edits and deletions.
- [ ] **Step 4:** `npm run build` and the check. Expected: build completes; check passes.
- [ ] **Step 5: Commit** `EchoPanel page: moved to echopanel.mikehole.com; old addresses forward there`.
- [ ] **Step 6: Ask to push** (publishes live). On yes: push; watch `Deploy to Cloudflare Pages`. Expected: success; `curl -sI https://mikehole.com/echopanel/` and `/echopanel` → 301 with `location: https://echopanel.mikehole.com/`; `/feed` still 301 to `/rss.xml`.

### Task 6: Docs point at the site

**Files:**
- Modify: `README.md` (a **Website** link to `https://echopanel.mikehole.com/` beside Download)
- Modify: `.claude/skills/echopanel/SKILL.md` (one line: the site is `site/`, deployed by `site.yml` on changes to `site/`, never releases)
- Modify: `.claude/skills/echopanel/references/codebase.md` (a `site/` row)

- [ ] **Step 1:** Make the edits; grep the repo for `mikehole.com/echopanel`. Expected: no matches outside `docs/superpowers/`.
- [ ] **Step 2: Commit** `Docs: EchoPanel's website`; push on the user's OK. Expected: neither `Release` nor `Site` runs (docs and `.claude` are ignored by both).

### Task 7: Visitor counts

- [ ] **Step 1: Ask the user** to turn on Cloudflare Web Analytics for `mikehole.com` and `echopanel.mikehole.com` (automatic setup, no snippet).
- [ ] **Step 2:** Expected: the live HTML of both sites contains `static.cloudflareinsights.com/beacon.min.js`; if Cloudflare asks for a manual snippet instead, record that as a ruling and add the snippet with the token the user gives, to `Site.astro` and mikehole.com's `Base.astro`.
