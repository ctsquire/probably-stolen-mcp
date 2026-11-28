import { readFile, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { errorCode } from './errors.ts';

/** Screenshot names the bridge writes: `screenshot-<request id>.jpg`. */
const screenshotName = /^screenshot-[a-f0-9]{32}\.jpg$/;

/**
 * Waits for the screenshot the game writes at the end of its frame, reads it, and deletes it.
 * The bridge renames the finished file into place, so a file that exists is complete.
 */
export async function readScreenshot(directory: string, fileName: string, signal?: AbortSignal, timeoutMs = 5_000): Promise<Buffer> {
  if (!screenshotName.test(fileName)) throw new Error('The game named an unexpected screenshot file.');
  const path = join(directory, fileName);
  const deadline = Date.now() + timeoutMs;
  for (;;) {
    signal?.throwIfAborted();
    try {
      const data = await readFile(path);
      await rm(path, { force: true });
      return data;
    } catch (error) {
      if (errorCode(error) !== 'ENOENT') throw error;
    }
    if (Date.now() >= deadline) throw new Error('The game did not finish the screenshot. Make sure its window is not minimised and try again.');
    await delay(50, undefined, { signal });
  }
}
