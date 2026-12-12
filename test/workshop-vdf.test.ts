import assert from 'node:assert/strict';
import { execFileSync } from 'node:child_process';
import { mkdtemp, readFile, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { describe, it } from 'node:test';
import { fileURLToPath } from 'node:url';
import { appId, changeNote, publishedFileId, vdfPath, workshopVdf } from '../windows/workshop-vdf.ts';

/**
 * Reads a flat VDF block the way SteamCMD does: quoted tokens, no escape sequences, so a value ends
 * at the next double quote. Returns the root key and its key-value pairs in order.
 */
function parseFlatVdf(text: string): { root: string; fields: [string, string][] } {
  const tokens: string[] = [];
  let index = 0;
  while (index < text.length) {
    const char = text.charAt(index);
    if (char === '"') {
      const end = text.indexOf('"', index + 1);
      assert.notEqual(end, -1, 'unterminated string');
      tokens.push(text.slice(index + 1, end));
      index = end + 1;
    } else if (char === '{' || char === '}') {
      tokens.push(char);
      index += 1;
    } else {
      assert.match(char, /\s/, `unexpected character ${char} at ${String(index)}`);
      index += 1;
    }
  }
  const [root, open, ...rest] = tokens;
  assert.ok(root !== undefined);
  assert.equal(open, '{');
  assert.equal(rest.pop(), '}');
  assert.equal(rest.length % 2, 0, 'keys and values must pair up');
  const fields: [string, string][] = [];
  for (let i = 0; i < rest.length; i += 2) fields.push([rest[i] ?? '', rest[i + 1] ?? '']);
  return { root, fields };
}

const item = {
  version: '1.2.3',
  contentFolder: 'C:\\runner\\temp\\workshop\\content',
  previewFile: 'C:\\runner\\temp\\workshop\\content\\preview.jpg',
  releaseNotes: '\nBridge: version 31.\n\n- `quit_game` reports "unknown" and C:\\path.\n\n',
};

describe('workshop_build_item VDF', () => {
  it('sets only the item, content, preview and change note, never the title or description', () => {
    const { root, fields } = parseFlatVdf(workshopVdf(item));
    assert.equal(root, 'workshopitem');
    assert.deepEqual(fields.map(([key]) => key), ['appid', 'publishedfileid', 'contentfolder', 'previewfile', 'changenote']);
    assert.equal(fields[0]?.[1], '4348910');
    assert.equal(fields[1]?.[1], '3848134342');
    assert.equal(appId, '4348910');
    assert.equal(publishedFileId, '3848134342');
  });

  it('writes absolute Windows paths with forward slashes, on any system', () => {
    const fields = new Map(parseFlatVdf(workshopVdf(item)).fields);
    assert.equal(fields.get('contentfolder'), 'C:/runner/temp/workshop/content');
    assert.equal(fields.get('previewfile'), 'C:/runner/temp/workshop/content/preview.jpg');
    assert.equal(vdfPath('C:/workshop-upload/content'), 'C:/workshop-upload/content');
  });

  it('refuses a relative or non-Windows path, and one with a double quote', () => {
    assert.throws(() => vdfPath('content'), /Not an absolute Windows path/);
    assert.throws(() => vdfPath('/home/runner/content'), /Not an absolute Windows path/);
    assert.throws(() => vdfPath('C:\\a"b'), /double quote/);
  });

  it('heads the change note with the version and keeps the notes, minus characters VDF cannot hold', () => {
    const note = new Map(parseFlatVdf(workshopVdf(item)).fields).get('changenote');
    assert.equal(note, "v1.2.3\n\nBridge: version 31.\n\n- `quit_game` reports 'unknown' and C:/path.");
    assert.equal(changeNote('1.2.3', 'a\r\nb'), 'v1.2.3\n\na\nb');
  });

  it('refuses empty notes and a version that is not x.y.z', () => {
    assert.throws(() => changeNote('1.2.3', ' \n\n'), /no notes for 1\.2\.3/);
    assert.throws(() => workshopVdf({ ...item, version: 'v1.2.3' }), /Not a release version/);
    assert.throws(() => workshopVdf({ ...item, version: '1.2' }), /Not a release version/);
  });

  it('turns the current CHANGELOG section into a VDF SteamCMD can read', async () => {
    const { version } = JSON.parse(await readFile(new URL('../package.json', import.meta.url), 'utf8')) as { version: string };
    const changelog = (await readFile(new URL('../CHANGELOG.md', import.meta.url), 'utf8')).replaceAll('\r\n', '\n');
    const section = changelog.split(/^## /m).find(part => part.startsWith(`${version}\n`));
    assert.ok(section !== undefined, `CHANGELOG.md has no section for ${version}`);
    const notes = section.slice(version.length + 1);
    const { fields } = parseFlatVdf(workshopVdf({ ...item, version, releaseNotes: notes }));
    assert.equal(new Map(fields).get('changenote'), changeNote(version, notes));
  });

  it('runs as a script, writing the file it prints', async () => {
    const script = fileURLToPath(new URL('../windows/workshop-vdf.ts', import.meta.url));
    assert.throws(() => execFileSync(process.execPath, [script], { stdio: 'pipe' }), /Usage: workshop-vdf\.ts/);
    const dir = await mkdtemp(join(tmpdir(), 'workshop-vdf-'));
    try {
      const notes = join(dir, 'notes.md');
      const out = join(dir, 'workshop_item.vdf');
      await writeFile(notes, item.releaseNotes);
      const printed = execFileSync(process.execPath, [script, '--version', '1.2.3', '--content', item.contentFolder,
        '--preview', item.previewFile, '--notes', notes, '--out', out], { encoding: 'utf8' });
      assert.equal(printed, workshopVdf(item));
      assert.equal(await readFile(out, 'utf8'), printed);
    } finally {
      await rm(dir, { recursive: true, force: true });
    }
  });
});
