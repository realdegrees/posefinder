import { clipFile } from './clip-file.mjs';

/** Leaves clips that are not recorded yet out of the page and the search index. Set SHOW_MISSING_CLIPS to see them. */
export function skipMissingClips() {
  return (tree) => {
    if (process.env.SHOW_MISSING_CLIPS) return;
    tree.children = tree.children.filter((node) => {
      if (node.type !== 'mdxJsxFlowElement' || node.name !== 'Clip') return true;
      const name = node.attributes.find((attribute) => attribute.name === 'name').value;
      return clipFile(name) !== undefined;
    });
  };
}
