// Checks the built site (dist/) before it's deployed: the page is there, its links and social
// preview point at echopanel.mikehole.com, every file it refers to exists, and nothing still
// points at the page's old home on mikehole.com. Prints one line per problem; exits 1 if any.
import { existsSync, readFileSync, readdirSync, statSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const dist = fileURLToPath(new URL('../dist/', import.meta.url));
const SITE = 'https://echopanel.mikehole.com/';
const DOWNLOAD = 'https://github.com/mikehole/EchoPanel/releases/latest/download/';
const problems = [];
const fail = (m) => problems.push(m);

function files(dir) {
  return readdirSync(dir).flatMap((n) => {
    const p = path.join(dir, n);
    return statSync(p).isDirectory() ? files(p) : [p];
  });
}

if (!existsSync(path.join(dist, 'index.html'))) {
  fail('dist/index.html is missing: build the site first (npm run build)');
} else {
  const index = readFileSync(path.join(dist, 'index.html'), 'utf8');
  if (!index.includes('<title>EchoPanel</title>')) fail('index.html: title is not "EchoPanel"');
  if (!new RegExp(`rel="canonical" href="${SITE}"`).test(index)) fail(`index.html: canonical is not ${SITE}`);
  if (!new RegExp(`property="og:image" content="${SITE}images/`).test(index)) fail(`index.html: og:image is not under ${SITE}images/`);
  for (const f of ['EchoPanel-Companion-Setup.exe', 'EchoPanel-Show-arm.apk']) {
    if (!index.includes(DOWNLOAD + f)) fail(`index.html: no download link for ${f}`);
  }
  if (!existsSync(path.join(dist, 'sitemap-index.xml'))) fail('sitemap-index.xml is missing');

  for (const file of files(dist).filter((f) => /\.(html|css|xml|txt)$/.test(f))) {
    const text = readFileSync(file, 'utf8');
    const rel = path.relative(dist, file);
    if (text.includes('mikehole.com/echopanel')) fail(`${rel}: still links mikehole.com/echopanel`);
    if (text.includes('/images/echopanel/')) fail(`${rel}: still uses /images/echopanel/`);
    if (!file.endsWith('.html')) continue;
    for (const [, attr, url] of text.matchAll(/\b(src|href|poster)="(\/[^"]*)"/g)) {
      if (url.startsWith('//')) continue;
      let p = decodeURI(url.split('#')[0].split('?')[0]);
      if (p.endsWith('/')) p += 'index.html';
      if (!existsSync(path.join(dist, p))) fail(`${rel}: ${attr}="${url}" doesn't exist in dist/`);
    }
  }
}

for (const p of problems) console.log(p);
process.exit(problems.length ? 1 : 0);
