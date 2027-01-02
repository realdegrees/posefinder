export const appName = 'Posefinder';
export const docsRoute = '/docs';

/** The release of the package these pages describe. */
export const packageVersion = '0.3.1';

/** The newest release that can be installed. Same as packageVersion once that is released. */
export const releasedVersion = '0.3.1';

/** Path below the domain, "/posefinder" on GitHub Pages. Set by next.config.mjs. */
export const basePath = process.env.NEXT_PUBLIC_BASE_PATH ?? '';

export const gitConfig = {
  user: 'realdegrees',
  repo: 'posefinder',
  branch: 'docs',
};

export const repositoryUrl = `https://github.com/${gitConfig.user}/${gitConfig.repo}`;
export const installUrl = `${repositoryUrl}.git#v${releasedVersion}`;

/** The published address. Files for AI assistants need complete links. */
export const siteUrl = `https://${gitConfig.user}.github.io/${gitConfig.repo}`;
