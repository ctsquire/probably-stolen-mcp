import { readFile, rm } from 'node:fs/promises';
import { join } from 'node:path';
import { setTimeout as delay } from 'node:timers/promises';
import { errorCode } from './errors.ts';

/** Screenshot names the bridge writes: `screenshot-<request id>.jpg`. */
const screenshotName = /^screenshot-[a-f0-9]{32}\.jpg$/;

/**
 * Errors worth retrying: the file does not exist yet, or (on Windows) something such as a virus
 * scanner still has the new file open.
 */
const retryableErrors = new Set(['ENOENT', 'EBUSY', 'EPERM', 'EACCES']);

export type ScreenshotOptions = {
  signal?: AbortSignal | undefined;
  timeoutMs?: number;
  pollMs?: number;
  /** Reads the file; replaceable in tests. */
  read?: (path: string) => Promise<Buffer>;
};

/**
 * Waits for the screenshot the game writes at the end of its frame, reads it, and deletes it.
 * The bridge renames the finished file into place, so a file that exists is complete. A file that
 * is still missing or locked when the wait ends is deleted if it can be, so it does not linger.
 */
export async function readScreenshot(directory: string, fileName: string, options: ScreenshotOptions = {}): Promise<Buffer> {
  if (!screenshotName.test(fileName)) throw new Error('The game named an unexpected screenshot file.');
  const { signal, timeoutMs = 5_000, pollMs = 50, read = (path: string) => readFile(path) } = options;
  const path = join(directory, fileName);
  const deadline = Date.now() + timeoutMs;
  try {
    for (;;) {
      signal?.throwIfAborted();
      try {
        const data = await read(path);
        await rm(path, { force: true });
        return data;
      } catch (error) {
        if (!retryableErrors.has(errorCode(error) ?? '')) throw error;
      }
      if (Date.now() >= deadline) throw new Error('The game did not finish the screenshot. Make sure its window is not minimised and try again.');
      await delay(pollMs, undefined, { signal });
    }
  } catch (error) {
    await rm(path, { force: true }).catch(() => undefined);
    throw error;
  }
}
