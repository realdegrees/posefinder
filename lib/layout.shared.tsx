import type { BaseLayoutProps } from 'fumadocs-ui/layouts/shared';
import { appName, packageVersion, repositoryUrl } from './shared';

export function baseOptions(): BaseLayoutProps {
  return {
    nav: {
      title: (
        <>
          <span className="font-semibold">{appName}</span>
          <span className="rounded-md border px-1.5 py-0.5 text-xs font-normal text-fd-muted-foreground">
            {packageVersion}
          </span>
        </>
      ),
    },
    githubUrl: repositoryUrl,
  };
}
