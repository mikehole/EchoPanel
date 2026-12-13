# EchoPanel's own site: echopanel.mikehole.com

A short design (a small change). Approved by: pending.

## Intent

EchoPanel's page leaves Mike's blog and becomes a site of its own at `echopanel.mikehole.com`,
with its source in the EchoPanel repository, so the site changes alongside the apps it describes.
Usage tracking covers both sites; the apps themselves stay silent, and GitHub's per-release download
counts stand in for app usage for now.

## Goals

- `https://echopanel.mikehole.com/` serves today's EchoPanel page: reel, features, how to get one,
  the Download box, status, how it was made. Same words, same look.
- The source lives in `site/` in this repo: the page, its images and the reel's video, and the tool
  that renders the reel (`site/reel/`, from mikehole.com's `tools/echopanel-reel/`).
- A push to main that changes `site/` deploys it; nothing else does.
- `mikehole.com/echopanel/` and the blog menu's **EchoPanel** link go to the new site (301), so old
  links keep working.
- Links that point at the page (README's Download link, the setup guide) use the new address.
- Cloudflare Web Analytics counts visitors on both sites.

## Non-goals

- No telemetry from the companion or the Show. App usage comes from GitHub's download counts.
- No click tracking yet (which button people press). Revisit with Umami if it's wanted.
- No new content or redesign; no docs site. Moving is the whole job.

## Anti-goals

- **A site edit must never publish an app release.** The release workflow already skips docs; it
  must also skip `site/**` and the site's own workflow file.
- No secret passes through Claude: the Cloudflare token goes from Cloudflare's dashboard straight
  into GitHub's secrets.
- No broken links in between: the blog keeps its copy of the page until the new site is live, and
  only then swaps it for the redirect.

## Approaches

1. **A GitHub workflow uploads to Cloudflare Pages** (chosen). Same as mikehole.com today; deploys
   show in GitHub next to the releases. Needs a Pages-only Cloudflare API token as a repo secret.
2. Cloudflare builds from the repo itself. No token or workflow, but builds happen out of sight of
   GitHub and the setup lives in dashboard settings.
3. A redirect only (`echopanel.mikehole.com` → `mikehole.com/echopanel/`). Ten minutes, but keeps the
   page in the blog; the user chose a site of its own.

## Decided

- **Stack:** Astro, like the blog, in `site/` with its own `package.json` and `.nvmrc` (Node and
  Astro versions as mikehole.com uses). Static output.
- **Layout (my call):** a small layout of its own: a slim header with the EchoPanel name and a GitHub
  link, a footer with "By Mike Hole" linking to mikehole.com plus the existing MIT/Amazon line. The
  blog's colours and fonts are copied in (the page uses its CSS variables), so it looks the same.
- **Deploy:** `.github/workflows/site.yml`, on push to main with `paths: site/**` and the workflow
  file itself, plus manual run. `npm ci`, `astro build`, `wrangler pages deploy site/dist
  --project-name=echopanel --branch=main`. Secrets `CLOUDFLARE_API_TOKEN` and
  `CLOUDFLARE_ACCOUNT_ID`.
- **Release workflow:** `paths-ignore` gains `site/**` and `.github/workflows/site.yml`. That edit
  itself touches `release.yml`, which would publish a release, so it's pushed on its own with
  `[skip ci]`, ahead of the site.
- **Redirect on the blog:** `public/_redirects` with `/echopanel` and `/echopanel/*` → 301 to
  `https://echopanel.mikehole.com/`; the menu link points there directly; the page, its images and
  the reel tool are removed from mikehole.com.

## The user's part (in Cloudflare and GitHub)

1. Create a Pages project named `echopanel` (Direct Upload) with production branch `main`, or sign wrangler in so Claude can, asking
   first.
2. Add the custom domain `echopanel.mikehole.com` to it (Cloudflare adds the DNS record itself).
3. Create an API token with **Account → Cloudflare Pages → Edit**, and add it and the account ID to
   EchoPanel's repo secrets.
4. Turn on Web Analytics for mikehole.com and the new site.

## Order

1. EchoPanel repo: `release.yml` ignore change, pushed alone with `[skip ci]`.
2. EchoPanel repo: `site/` and `site.yml`; preview locally; push once the user's Cloudflare part is
   done; check the live site.
3. mikehole.com: redirect, menu link, page removed; push (live) on the user's OK; check the old
   address redirects.
4. README and setup guide links to the new address (docs only, no release).

## Left to the builder

The slim header and footer's exact styling; whether the reel tool's README needs path changes;
`robots`/sitemap for the new site.
