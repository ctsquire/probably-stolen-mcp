import assert from 'node:assert/strict';
import { describe, it } from 'node:test';
import { guideSections, parseGuide, slugify } from '../src/guide.ts';
import { gameTools } from '../src/game-tools.ts';

describe('gameplay guide', () => {
  it('splits the guide into sections at level-two headings', () => {
    const sections = parseGuide('# Title\n\nIntro.\n\n## Scavenge after closing\n\nStep one.\n\n### Detail\n\nMore.\n\n## Bargain\n\nOffer.\n');
    assert.deepEqual(sections.map(({ slug, title }) => ({ slug, title })), [
      { slug: 'scavenge-after-closing', title: 'Scavenge after closing' },
      { slug: 'bargain', title: 'Bargain' },
    ]);
    assert.match(sections[0]?.markdown ?? '', /### Detail\n\nMore\.$/);
  });

  it('points links to the other docs pages at the repository', () => {
    const [section] = parseGuide('## Tools\n\nSee [tools.md](tools.md).');
    assert.match(section?.markdown ?? '', /\(https:\/\/github\.com\/ctsquire\/probably-stolen-mcp\/blob\/main\/docs\/tools\.md\)/);
  });

  it('makes URL-safe slugs', () => {
    assert.equal(slugify('Wholesale, barter, and information dealers'), 'wholesale-barter-and-information-dealers');
    assert.equal(slugify('Use the alarm or shotgun'), 'use-the-alarm-or-shotgun');
  });

  it('reads the bundled guide, whose *_action tools all exist', () => {
    const sections = guideSections();
    assert.ok(sections.length >= 10, `found ${String(sections.length)} sections`);
    assert.equal(new Set(sections.map(({ slug }) => slug)).size, sections.length, 'section slugs must be unique');
    const names = new Set(gameTools.map(({ name }) => name));
    const text = sections.map(({ markdown }) => markdown).join('\n');
    for (const [, name] of text.matchAll(/`([a-z_]+_action)`/g)) {
      assert.ok(name && names.has(name), `the guide mentions ${String(name)}, which is not a tool`);
    }
  });

  it('returns no sections when the guide is missing', () => {
    assert.deepEqual(guideSections(new URL('./missing-guide.md', import.meta.url)), []);
  });
});
