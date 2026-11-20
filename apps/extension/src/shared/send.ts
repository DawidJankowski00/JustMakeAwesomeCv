import { browser } from 'wxt/browser';
import type { Message, MessageType, Responses } from './messages';

/** How the service worker answers a message (errors cannot cross the message channel as such). */
export type Envelope = { ok: true; value: unknown } | { ok: false; error: string };

/** Sends a message to the service worker and returns its typed response. */
export async function send<T extends MessageType>(
  message: Extract<Message, { type: T }>,
): Promise<Responses[T]> {
  const envelope = await browser.runtime.sendMessage<typeof message, Envelope | undefined>(message);
  if (!envelope?.ok) {
    throw new Error(envelope?.error ?? 'No response from the extension.');
  }

  return envelope.value as Responses[T];
}
