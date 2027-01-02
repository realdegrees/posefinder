import { llms, loader } from 'fumadocs-core/source';
import { posix } from 'node:path';
import { docsRoute, siteUrl } from './shared';
import { defineDocs } from 'fumadocs-mdx/macro';
import { applyMdxPreset } from 'fumadocs-mdx/config';
import { skipMissingClips } from './skip-missing-clips.mjs';
import { metaSchema, pageSchema } from 'fumadocs-core/source/schema';

const docs = defineDocs({
  dir: 'content/docs',
  docs: {
    schema: pageSchema,
    mdxOptions: applyMdxPreset({ remarkPlugins: (plugins) => [skipMissingClips, ...plugins] }),
  },
  meta: {
    schema: metaSchema,
  },
});

// See https://fumadocs.dev/docs/headless/source-api for more info
export const source = loader(docs.toFumadocsSource(), {
  baseUrl: docsRoute,
  plugins: [],
});

const markdownUrl = (path: string) => `${siteUrl}/llms.mdx${path}`;

/** The page as Markdown, without clips and with complete links to the other Markdown files. */
function plain(text: string, path: string) {
  return text
    .replace(/<Clip [^>]*\/>\n*/g, '')
    .replace(/<Clip [^>]*>\n?([\s\S]*?)\n?<\/Clip>/g, '$1')
    .replace(/<\/?Steps?>\n*/g, '')
    .replace(/\]\((\.[^)#]*)\.mdx(#[^)]*)?\)/g, (_, link: string, anchor = '') => {
      const target = posix.join(docsRoute, posix.dirname(path), link).replace(/\/index$/, '');
      return `](${markdownUrl(target)}.md${anchor})`;
    });
}

export const docsLlms = llms(source, {
  renderPage: async (page) => `# ${page.data.title}

${page.data.description}

${plain(await page.data.getText('processed'), page.path)}`,
  // link to the files under `/llms.mdx`
  renderUrl: (item) => (/^\/.*\.(md|txt)$/.test(item.url) ? markdownUrl(item.url) : `${siteUrl}${item.url}`),
});
