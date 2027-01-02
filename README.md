# Posefinder documentation

The website for [Posefinder](https://github.com/realdegrees/posefinder), built with [Fumadocs](https://fumadocs.dev). It lives on the branch `docs`, apart from the package.

```bash
npm install
npm run dev
```

- Pages are in `content/docs`, the order of the menu in the `meta.json` files.
- `packageVersion` in `lib/shared.ts` is the package version the pages describe. It appears next to the title and in the install address.
- `<Clip name="aiming" alt="..." />` shows `public/clips/aiming.mp4` (or `.webp`). The video loads and plays while it is in view. Its first picture is `aiming.jpg`, made with `ffmpeg -i aiming.mp4 -frames:v 1 -q:v 4 aiming.jpg`. Videos are H.264 (yuv420p) without sound, 1640 x 920, with `-movflags +faststart`, at most 5 MB. A clip without a file is left out. `SHOW_MISSING_CLIPS=1 npm run dev` shows all clips still to be recorded.

Every push to `docs` builds and publishes the site.
