import { docsLlms } from '@/lib/source';
import { appName, installUrl, packageVersion, siteUrl } from '@/lib/shared';

export const revalidate = false;

export async function GET() {
  const pages = await (await docsLlms.serve('/llms.txt'))!.text();
  return new Response(`# ${appName}

> Motion matching for Unity 6. These pages describe version ${packageVersion}, installed with ${installUrl}

All pages in one file: ${siteUrl}/llms-full.txt

${pages.replace(/^# /, '## ')}`);
}
