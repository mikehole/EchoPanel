// @ts-check
import { defineConfig } from 'astro/config';
import sitemap from '@astrojs/sitemap';

// EchoPanel's website. Deployed to Cloudflare Pages by .github/workflows/site.yml.
export default defineConfig({
  site: 'https://echopanel.mikehole.com',
  trailingSlash: 'ignore',
  integrations: [sitemap()],
});
