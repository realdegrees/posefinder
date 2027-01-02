import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { clipFile } from '@/lib/clip-file.mjs';
import { basePath } from '@/lib/shared';
import { ClipVideo } from './clip-video';

/** A looping clip from public/clips. A clip that is not recorded yet only shows as a labelled box if SHOW_MISSING_CLIPS is set. */
export function Clip({ name, alt, children }: { name: string; alt: string; children?: React.ReactNode }) {
  const file = clipFile(name);
  const src = `${basePath}/clips/${file}`;
  const poster = existsSync(join(process.cwd(), 'public/clips', `${name}.jpg`)) ? `${basePath}/clips/${name}.jpg` : undefined;
  if (!file && !process.env.SHOW_MISSING_CLIPS) return null;

  return (
    <figure className="not-prose my-6">
      {file?.endsWith('.mp4') ? (
        <ClipVideo src={src} poster={poster} alt={alt} />
      ) : file ? (
        // eslint-disable-next-line @next/next/no-img-element
        <img src={src} alt={alt} width={820} height={460} loading="lazy" className="w-full rounded-lg border" />
      ) : (
        <div className="flex aspect-[820/460] w-full flex-col items-center justify-center gap-2 rounded-lg border border-dashed p-6 text-center text-sm text-fd-muted-foreground">
          <span className="font-medium text-fd-foreground">Clip still to come</span>
          <span className="max-w-md">{alt}</span>
        </div>
      )}
      {children && <figcaption className="mt-2 text-sm text-fd-muted-foreground">{children}</figcaption>}
    </figure>
  );
}
