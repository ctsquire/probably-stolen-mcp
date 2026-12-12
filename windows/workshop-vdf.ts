// Writes the workshop_build_item file that SteamCMD (Valve's command-line Steam client) reads to
// update the Workshop item. The file is in Valve's VDF text format: quoted keys and values in braces.
//
// The title and description are left out on purpose, so an upload never overwrites the listing text
// maintained from windows/workshop-description.bbcode.
//
// Usage (the release workflow's workshop job):
//   node windows/workshop-vdf.ts --version 0.16.1 --content <dir> --preview <jpg> --notes <md> --out <vdf>
import { readFile, writeFile } from 'node:fs/promises';
import { resolve } from 'node:path';
import { pathToFileURL } from 'node:url';
import { parseArgs } from 'node:util';

/** The game's Steam app ID (windows/verify-workshop-build.ps1 reads appmanifest_4348910.acf). */
export const appId = '4348910';
/** The existing Workshop item that each release updates. */
export const publishedFileId = '3848134342';

export type WorkshopItem = {
  version: string;
  contentFolder: string;
  previewFile: string;
  /** This version's CHANGELOG.md section, as .github/scripts/release-notes.sh prints it. */
  releaseNotes: string;
};

/**
 * Valve's samples write paths like "..\content\" with a bare backslash before the closing quote, so
 * SteamCMD's VDF reader does not treat backslash as an escape. A double quote therefore cannot be
 * escaped: it would end the value. The upload runs on Windows, so a path must be an absolute Windows
 * path; it is written with forward slashes, which Windows accepts. The file can be written on any
 * system (the release workflow writes it on Linux).
 */
export function vdfPath(path: string): string {
  if (!/^[A-Za-z]:[\\/]/.test(path)) throw new Error(`Not an absolute Windows path: ${path}`);
  if (path.includes('"')) throw new Error(`A VDF path cannot contain a double quote: ${path}`);
  return path.replaceAll('\\', '/');
}

/**
 * The change note shown on the item's Change Notes tab. Double quotes become single quotes and
 * backslashes become forward slashes, because neither can be written safely inside a VDF value (see
 * vdfPath). Blank lines at either end are dropped. Steam shows the text as BBCode, so Markdown such
 * as backticks appears as written.
 */
export function changeNote(version: string, releaseNotes: string): string {
  const body = releaseNotes.replaceAll('\r\n', '\n').replaceAll('"', "'").replaceAll('\\', '/').trim();
  if (body === '') throw new Error(`The CHANGELOG has no notes for ${version}.`);
  return `v${version}\n\n${body}`;
}

export function workshopVdf(item: WorkshopItem): string {
  if (!/^\d+\.\d+\.\d+$/.test(item.version)) throw new Error(`Not a release version: ${item.version}`);
  const fields: [string, string][] = [
    ['appid', appId],
    ['publishedfileid', publishedFileId],
    ['contentfolder', vdfPath(item.contentFolder)],
    ['previewfile', vdfPath(item.previewFile)],
    ['changenote', changeNote(item.version, item.releaseNotes)],
  ];
  return `"workshopitem"\n{\n${fields.map(([key, value]) => `\t"${key}"\t"${value}"\n`).join('')}}\n`;
}

async function main(): Promise<void> {
  const { values } = parseArgs({
    options: {
      version: { type: 'string' },
      content: { type: 'string' },
      preview: { type: 'string' },
      notes: { type: 'string' },
      out: { type: 'string' },
    },
    strict: true,
  });
  const { version, content, preview, notes, out } = values;
  if (version === undefined || content === undefined || preview === undefined || notes === undefined || out === undefined) {
    throw new Error('Usage: workshop-vdf.ts --version <x.y.z> --content <dir> --preview <jpg> --notes <md> --out <vdf>');
  }
  const vdf = workshopVdf({
    version,
    contentFolder: content,
    previewFile: preview,
    releaseNotes: await readFile(notes, 'utf8'),
  });
  await writeFile(out, vdf, 'utf8');
  process.stdout.write(vdf);
}

if (process.argv[1] !== undefined && pathToFileURL(resolve(process.argv[1])).href === import.meta.url) {
  await main();
}
