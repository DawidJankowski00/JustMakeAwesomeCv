import { useEffect, useState } from 'react';
import { useEditorStore } from '../store';

/** Short status message at the bottom of the screen (announced to screen readers). */
export function Toast() {
  const toast = useEditorStore((s) => s.toast);
  const [hiddenId, setHiddenId] = useState<number | null>(null);
  const visible = toast !== null && toast.id !== hiddenId;

  useEffect(() => {
    if (!toast) {
      return;
    }

    const timer = setTimeout(
      () => {
        setHiddenId(toast.id);
      },
      Math.max(1800, toast.message.length * 60),
    ); // Longer messages take longer to read.
    return () => {
      clearTimeout(timer);
    };
  }, [toast]);

  return (
    <div className={`toast${visible ? ' show' : ''}`} role="status" aria-live="polite">
      {toast?.message}
    </div>
  );
}
