import { readFileSync } from 'node:fs';

/** Resource URI of the whole gameplay guide; each section is served at `<guideUri>/<slug>`. */
export const guideUri = 'probably-stolen://guide/gameplay';

export type GuideSection = { slug: string; title: string; markdown: string };

/** docs/gameplay.md: next to `dist` in the npm package, next to `src` in a checkout. */
const defaultGuidePath = new URL('../docs/gameplay.md', import.meta.url);

export function slugify(title: string): string {
  return title.toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-|-$/g, '');
}

/**
 * Splits the guide at its `## ` headings. Links to the other docs pages are rewritten to the
 * repository so they still resolve when a client shows the text on its own.
 */
export function parseGuide(markdown: string): GuideSection[] {
  const sections: GuideSection[] = [];
  const text = markdown.replace(/\]\((tools|gameplay|development)\.md\)/g, '](https://github.com/ctsquire/probably-stolen-mcp/blob/main/docs/$1.md)');
  for (const part of text.split(/^(?=## )/m)) {
    const title = /^## (.+)$/m.exec(part)?.[1]?.trim();
    if (!title || !part.startsWith('## ')) continue;
    sections.push({ slug: slugify(title), title, markdown: part.trim() });
  }
  return sections;
}

/** Reads the bundled guide, or returns no sections when the file is missing. */
export function guideSections(path: URL | string = defaultGuidePath): GuideSection[] {
  try {
    return parseGuide(readFileSync(path, 'utf8'));
  } catch {
    return [];
  }
}
