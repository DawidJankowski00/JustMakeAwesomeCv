import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { MAX_PDF_BYTES, useProposeFromPdf, type ProposeFromDocumentResult } from './proposalsApi';

/** The user's own CV or LinkedIn profile as a PDF: what is read there becomes proposals to review. */
export function PdfImport() {
  const { t } = useTranslation();
  const [status, setStatus] = useState<string | null>(null);
  const propose = useProposeFromPdf();

  const summary = (result: ProposeFromDocumentResult) => {
    const done = t('proposals.pdf.done', {
      created: result.created.length,
      saved: result.autoSaved.length,
      known: result.skippedIdentical + result.skippedPending,
      refused: result.refused.length,
    });
    return result.unknownSkills.length > 0
      ? `${done} ${t('proposals.pdf.unknownSkills', { names: result.unknownSkills.join(', ') })}`
      : done;
  };

  return (
    <div className="space-y-1">
      <label htmlFor="proposal-pdf" className="block text-sm font-medium text-slate-900">
        {t('proposals.addFromPdf')}
      </label>
      <input
        id="proposal-pdf"
        type="file"
        accept="application/pdf,.pdf"
        disabled={propose.isPending}
        aria-describedby="proposal-pdf-hint"
        className="block text-sm"
        onChange={(event) => {
          const file = event.currentTarget.files?.[0];
          event.currentTarget.value = '';
          if (!file) {
            return;
          }
          if (file.size > MAX_PDF_BYTES) {
            setStatus(t('error.document_too_large'));
            return;
          }
          setStatus(t('proposals.pdf.reading'));
          propose.mutate(file, {
            onSuccess: (result) => {
              setStatus(summary(result));
            },
            onError: (err) => {
              setStatus(t(errorKey(err)));
            },
          });
        }}
      />
      <p id="proposal-pdf-hint" className="max-w-3xl text-xs text-slate-600">
        {t('proposals.addFromPdfHint')}
      </p>
      {status && (
        <p role="status" aria-live="polite" className="pt-2 text-sm text-slate-700">
          {status}
        </p>
      )}
    </div>
  );
}
