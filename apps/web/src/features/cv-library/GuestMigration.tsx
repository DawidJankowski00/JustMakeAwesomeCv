import type { CvState } from '@jmac/cv-engine';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { readGuestCvs, removeGuestCv, type GuestCv } from '../../shared/guestStorage';
import { createCv, cvKeys } from './api';

const DISMISSED_KEY = 'jmac:migrate:dismissed';

/**
 * The same guest CV (id, name and content) always gets the same key, so a retried move does not create
 * a second copy. The key covers everything the API compares: two guest CVs with the same content but
 * different names get different keys (the API rejects a key reused with another request body).
 */
async function moveKey(id: string, name: string, cv: CvState): Promise<string> {
  const digest = await crypto.subtle.digest(
    'SHA-256',
    new TextEncoder().encode(JSON.stringify({ id, name, cv })),
  );
  const hex = Array.from(new Uint8Array(digest), (b) => b.toString(16).padStart(2, '0')).join('');
  return `guest-${hex.slice(0, 48)}`;
}

function guestName(item: GuestCv, fallback: string): string {
  if (item.name?.trim()) {
    return item.name.trim().slice(0, 200);
  }

  const parts = [item.data.personal.fullName, item.data.personal.title]
    .map((s) => s.trim())
    .filter(Boolean);
  return (parts.join(' — ') || fallback).slice(0, 200);
}

function isDismissed(): boolean {
  try {
    return sessionStorage.getItem(DISMISSED_KEY) === '1';
  } catch {
    return false;
  }
}

/** Offers to move the CVs kept in this browser (guest mode) to the account. */
export function GuestMigration({ onMessage }: { onMessage: (message: string) => void }) {
  const { t } = useTranslation();
  const client = useQueryClient();
  const guest = useQuery({ queryKey: ['guest-cvs'], queryFn: readGuestCvs, staleTime: 0 });
  const [dismissed, setDismissed] = useState(isDismissed);
  const [moving, setMoving] = useState(false);
  const count = guest.data?.length ?? 0;

  if (dismissed || count === 0) {
    return null;
  }

  const move = async () => {
    setMoving(true);
    let moved = 0;
    let failed = false;
    // One by one, removing each from the browser once it is in the account: a retry moves only the rest.
    for (const item of guest.data ?? []) {
      try {
        const name = guestName(item, t('migrate.current'));
        await createCv(name, item.data, await moveKey(item.id, name, item.data));
        await removeGuestCv(item.id);
        moved++;
      } catch {
        failed = true;
      }
    }

    setMoving(false);
    await Promise.all([
      client.invalidateQueries({ queryKey: cvKeys.all }),
      client.invalidateQueries({ queryKey: ['guest-cvs'] }),
    ]);
    onMessage(failed ? t('migrate.failed') : t('migrate.done', { n: moved }));
  };

  return (
    <section
      aria-labelledby="migrate-title"
      className="mb-8 rounded-xl border border-blue-200 bg-blue-50 p-5"
    >
      <h2 id="migrate-title" className="font-semibold">
        {t('migrate.title')}
      </h2>
      <p className="mt-1 text-slate-700">{t('migrate.text', { n: count })}</p>
      <div className="mt-3 flex gap-3">
        <button
          type="button"
          disabled={moving}
          className="rounded-md bg-blue-700 px-4 py-2 font-semibold text-white hover:bg-blue-800 disabled:opacity-60"
          onClick={() => void move()}
        >
          {moving ? t('migrate.moving') : t('migrate.button')}
        </button>
        <button
          type="button"
          className="rounded-md border border-slate-300 bg-white px-4 py-2 hover:bg-slate-100"
          onClick={() => {
            try {
              sessionStorage.setItem(DISMISSED_KEY, '1');
            } catch {
              // Only hidden for this page view then.
            }

            setDismissed(true);
          }}
        >
          {t('migrate.dismiss')}
        </button>
      </div>
    </section>
  );
}
