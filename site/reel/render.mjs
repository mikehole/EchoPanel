import { chromium } from 'playwright-core';
import { writeFileSync } from 'node:fs';
const FPS = 30, SECONDS = 24, W = 1920, H = 1080, BITRATE = +(process.env.BITRATE ?? 3_000_000);
const b = await chromium.launch({ channel: 'msedge', headless: true });
const scene = await b.newPage({ viewport: { width: W, height: H } });
await scene.goto(new URL('./scene.html?render', import.meta.url).href);
await scene.evaluate(() => window.reelReady);
const enc = await b.newPage();
await enc.goto(new URL('./enc.html', import.meta.url).href);
await enc.addScriptTag({ path: new URL('./node_modules/mp4-muxer/build/mp4-muxer.js', import.meta.url).pathname.slice(1) });
await enc.evaluate(({ W, H, FPS, BITRATE }) => {
  window.muxer = new Mp4Muxer.Muxer({ target: new Mp4Muxer.ArrayBufferTarget(), video: { codec: 'avc', width: W, height: H, frameRate: FPS }, fastStart: 'in-memory' });
  window.encoder = new VideoEncoder({ output: (c, m) => muxer.addVideoChunk(c, m), error: e => { window.encErr = String(e); } });
  encoder.configure({ codec: 'avc1.640028', width: W, height: H, bitrate: BITRATE, framerate: FPS, avc: { format: 'avc' } });
  window.addFrame = async (b64, i) => {
    const bmp = await createImageBitmap(await (await fetch('data:image/jpeg;base64,' + b64)).blob());
    const f = new VideoFrame(bmp, { timestamp: Math.round(i * 1e6 / FPS), duration: Math.round(1e6 / FPS) });
    encoder.encode(f, { keyFrame: i % (FPS * 2) === 0 }); f.close(); bmp.close();
    while (encoder.encodeQueueSize > 6) await new Promise(r => setTimeout(r, 5));
    return window.encErr ?? null;
  };
}, { W, H, FPS, BITRATE });
const frames = FPS * SECONDS, t0 = Date.now();
for (let i = 0; i < frames; i++) {
  await scene.evaluate(ms => window.reelSeek(ms), i * 1000 / FPS);
  const jpg = await scene.screenshot({ type: 'jpeg', quality: 94 });
  if (i === FPS * 3) writeFileSync(new URL('../public/images/reel-poster.jpg', import.meta.url), jpg);
  const err = await enc.evaluate(([b64, i]) => window.addFrame(b64, i), [jpg.toString('base64'), i]);
  if (err) throw new Error(err);
  if (i % 90 === 0) console.log(`frame ${i}/${frames} ${((Date.now() - t0) / 1000).toFixed(0)}s`);
}
const b64 = await enc.evaluate(async () => {
  await encoder.flush(); muxer.finalize();
  const blob = new Blob([muxer.target.buffer]);
  return await new Promise(r => { const fr = new FileReader(); fr.onload = () => r(fr.result.split(',')[1]); fr.readAsDataURL(blob); });
});
writeFileSync(process.env.OUT ?? new URL('../public/images/reel.mp4', import.meta.url), Buffer.from(b64, 'base64'));
console.log('done', ((Date.now() - t0) / 1000).toFixed(0) + 's');
await b.close();
