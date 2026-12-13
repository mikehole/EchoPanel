# EchoPanel highlight reel

Renders `site/public/images/reel.mp4` (and `reel-poster.jpg`, the frame at 3 s) for the
EchoPanel website, from the screenshots in `site/public/images/`.

`scene.html` is the reel: a 24-second 3D scene of those screenshots, drawn with CSS and the Web
Animations API. Open it in a browser to watch it play. `render.mjs` drives the installed Microsoft
Edge headless, steps the scene's clock frame by frame (30 fps, 1920 × 1080), and encodes the frames
to H.264 with the browser's own `VideoEncoder`, written to MP4 by `mp4-muxer`. No ffmpeg needed.

```powershell
cd site/reel
npm install
npm run render          # about a minute; BITRATE=2000000 npm run render for a smaller file
```

Change the screenshots, captions or camera moves in `scene.html`, then render again. The last frame
matches the first, so the video loops without a jump: keep shot E ending on `START`.
