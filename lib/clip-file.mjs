import { existsSync } from 'node:fs';
import { join } from 'node:path';

/** The file of a clip in public/clips: a video, or an animated image. Undefined if the clip is not recorded yet. */
export function clipFile(name) {
  return [`${name}.mp4`, `${name}.webp`].find((file) => existsSync(join(process.cwd(), 'public/clips', file)));
}
