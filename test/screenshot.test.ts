import assert from 'node:assert/strict';
import { mkdtemp, readdir, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { describe, it } from 'node:test';
import { readScreenshot } from '../src/screenshot.ts';

const name = `screenshot-${'a'.repeat(32)}.jpg`;

function locked(): Error {
  return Object.assign(new Error('EBUSY: resource busy or locked'), { code: 'EBUSY' });
}

describe('screenshot reader', () => {
  it('waits while a scanner briefly holds the new file open, then reads and deletes it', async () => {
    const directory = await mkdtemp(join(tmpdir(), 'probably-stolen-shot-'));
    try {
      await writeFile(join(directory, name), 'jpeg');
      let attempts = 0;
      const data = await readScreenshot(directory, name, {
        pollMs: 5,
        read: async path => {
          if (++attempts < 3) throw locked();
          const { readFile } = await import('node:fs/promises');
          return readFile(path);
        },
      });
      assert.equal(data.toString(), 'jpeg');
      assert.equal(attempts, 3);
      assert.deepEqual(await readdir(directory), []);
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });

  it('deletes a screenshot that stays locked past the timeout', async () => {
    const directory = await mkdtemp(join(tmpdir(), 'probably-stolen-shot-'));
    try {
      await writeFile(join(directory, name), 'jpeg');
      await assert.rejects(
        readScreenshot(directory, name, { timeoutMs: 30, pollMs: 5, read: () => Promise.reject(locked()) }),
        /did not finish the screenshot/,
      );
      assert.deepEqual(await readdir(directory), []);
    } finally {
      await rm(directory, { recursive: true, force: true });
    }
  });

  it('refuses unexpected file names and passes other errors on', async () => {
    await assert.rejects(readScreenshot(tmpdir(), '../secret.jpg'), /unexpected screenshot file/);
    const broken = Object.assign(new Error('EIO'), { code: 'EIO' });
    await assert.rejects(readScreenshot(tmpdir(), name, { read: () => Promise.reject(broken) }), /EIO/);
  });
});
