import { newIdempotencyKey } from '@jmac/api-client';
import { useId, useState, type ReactNode, type SyntheticEvent } from 'react';
import { config } from '../shared/config';
import { stageKey, type Translate } from '../shared/i18n';
import { OFFER_LIMITS, type AccountState, type SaveResult, type StageId } from '../shared/messages';
import { send } from '../shared/send';
import { SignIn } from '../ui/SignIn';
import {
  periodKey,
  periods,
  serverErrors,
  toRequest,
  validate,
  workModeKey,
  workModes,
  type FormErrors,
  type FormField,
  type FormValues,
} from './formValues';

const STAGE_CHOICES: readonly StageId[] = ['Saved', 'Applied'];

interface Props {
  t: Translate;
  tabId: number | null;
  initial: FormValues;
  /** The page could not be read: the user fills in the form. */
  unreadable: boolean;
  account: AccountState;
  onSignedIn: () => void;
  /** Whether the form holds edits that are not saved (a new draft must not replace them silently). */
  onEdited?: (edited: boolean) => void;
}

/** Preview of the offer read from the page; nothing is sent until the user clicks Save. */
export function OfferForm({ t, tabId, initial, unreadable, account, onSignedIn, onEdited }: Props) {
  const [values, setValues] = useState(initial);
  const [errors, setErrors] = useState<FormErrors>({});
  const [busy, setBusy] = useState(false);
  const [result, setResult] = useState<SaveResult | null>(null);
  // Retries of the same values reuse the key, so the API never saves the offer twice.
  const [key, setKey] = useState<string | null>(null);
  const formId = useId();

  const change = <F extends FormField>(field: F, value: FormValues[F]) => {
    setKey(null);
    onEdited?.(true);
    setValues((current) => ({ ...current, [field]: value }));
    setErrors((current) => ({ ...current, [field]: undefined }));
  };

  async function submit(event: SyntheticEvent) {
    event.preventDefault();
    const found = validate(values, t);
    setErrors(found);
    if (Object.keys(found).length > 0) {
      return;
    }

    const idempotencyKey = key ?? newIdempotencyKey();
    setKey(idempotencyKey);
    setBusy(true);
    setResult(null);
    try {
      const saved = await send({
        type: 'save',
        tabId,
        idempotencyKey,
        offer: toRequest(values, t),
      });
      setResult(saved);
      if (saved.kind === 'saved' || saved.kind === 'queued' || saved.kind === 'duplicate') {
        onEdited?.(false);
      }

      if (saved.kind === 'invalid') {
        setErrors(serverErrors(saved.errors));
      }
    } catch {
      setResult({ kind: 'error', code: 'extension_error' });
    } finally {
      setBusy(false);
    }
  }

  if (result?.kind === 'saved' || result?.kind === 'queued' || result?.kind === 'duplicate') {
    return <Done t={t} result={result} />;
  }

  const field = (name: FormField, label: string, input: (props: InputProps) => ReactNode) => {
    const id = `${formId}-${name}`;
    const error = errors[name];
    return (
      <div>
        <label htmlFor={id} className="field-label">
          {label}
        </label>
        {input({
          id,
          'aria-invalid': error ? true : undefined,
          'aria-describedby': error ? `${id}-error` : undefined,
          className: 'field-input',
        })}
        {error && (
          <p id={`${id}-error`} className="field-error">
            {error}
          </p>
        )}
      </div>
    );
  };

  const text =
    (
      name: Exclude<
        FormField,
        'workMode' | 'salaryPeriod' | 'salaryGross' | 'stage' | 'cvLanguage'
      >,
    ) =>
    (props: InputProps) => (
      <input
        {...props}
        value={values[name]}
        onChange={(event) => {
          change(name, event.target.value);
        }}
      />
    );

  return (
    <div className="space-y-3">
      <form onSubmit={(event) => void submit(event)} noValidate className="space-y-3">
        <p className="rounded-md bg-slate-100 p-2 text-xs text-slate-700">
          {unreadable ? t('panel.unreadable') : t('panel.checkFields')}
        </p>
        {field('title', t('field.title'), (props) =>
          text('title')({ ...props, maxLength: OFFER_LIMITS.title }),
        )}
        {field('company', t('field.company'), (props) =>
          text('company')({ ...props, maxLength: OFFER_LIMITS.company }),
        )}
        <div className="grid grid-cols-2 gap-2">
          {field('location', t('field.location'), (props) =>
            text('location')({ ...props, maxLength: OFFER_LIMITS.location }),
          )}
          {field('workMode', t('field.workMode'), (props) => (
            <select
              {...props}
              value={values.workMode}
              onChange={(event) => {
                change('workMode', event.target.value as FormValues['workMode']);
              }}
            >
              {workModes.map((mode) => (
                <option key={mode} value={mode}>
                  {t(workModeKey(mode))}
                </option>
              ))}
            </select>
          ))}
        </div>
        <fieldset className="space-y-2">
          <legend className="field-label">{t('field.salary')}</legend>
          <div className="grid grid-cols-3 gap-2">
            {field('salaryMin', t('field.salaryMin'), (props) =>
              text('salaryMin')({ ...props, inputMode: 'decimal' }),
            )}
            {field('salaryMax', t('field.salaryMax'), (props) =>
              text('salaryMax')({ ...props, inputMode: 'decimal' }),
            )}
            {field('salaryCurrency', t('field.currency'), (props) =>
              text('salaryCurrency')({ ...props, maxLength: 3 }),
            )}
          </div>
          <div className="grid grid-cols-2 gap-2">
            {field('salaryPeriod', t('field.period'), (props) => (
              <select
                {...props}
                value={values.salaryPeriod}
                onChange={(event) => {
                  change('salaryPeriod', event.target.value as FormValues['salaryPeriod']);
                }}
              >
                <option value="">–</option>
                {periods.map((period) => (
                  <option key={period} value={period}>
                    {t(periodKey(period))}
                  </option>
                ))}
              </select>
            ))}
            {field('salaryGross', t('field.gross'), (props) => (
              <select
                {...props}
                value={values.salaryGross}
                onChange={(event) => {
                  change('salaryGross', event.target.value as FormValues['salaryGross']);
                }}
              >
                <option value="">–</option>
                <option value="gross">{t('salary.gross')}</option>
                <option value="net">{t('salary.net')}</option>
              </select>
            ))}
          </div>
        </fieldset>
        {field('skills', t('field.skills'), (props) => (
          <textarea
            {...props}
            rows={2}
            value={values.skills}
            onChange={(event) => {
              change('skills', event.target.value);
            }}
          />
        ))}
        {field('description', t('field.description'), (props) => (
          <textarea
            {...props}
            rows={8}
            value={values.description}
            onChange={(event) => {
              change('description', event.target.value);
            }}
          />
        ))}
        {field('url', t('field.url'), (props) =>
          text('url')({ ...props, type: 'url', maxLength: OFFER_LIMITS.url }),
        )}
        {field('applyUrl', t('field.applyUrl'), (props) =>
          text('applyUrl')({ ...props, type: 'url', maxLength: OFFER_LIMITS.url }),
        )}
        <div className="grid grid-cols-2 gap-2">
          {field('stage', t('field.stage'), (props) => (
            <select
              {...props}
              value={values.stage}
              onChange={(event) => {
                change('stage', event.target.value as StageId);
              }}
            >
              {STAGE_CHOICES.map((stage) => (
                <option key={stage} value={stage}>
                  {t(stageKey(stage))}
                </option>
              ))}
            </select>
          ))}
          {field('cvLanguage', t('field.cvLanguage'), (props) => (
            <select
              {...props}
              value={values.cvLanguage}
              onChange={(event) => {
                change('cvLanguage', event.target.value as FormValues['cvLanguage']);
              }}
            >
              <option value="">{t('cvLanguage.none')}</option>
              <option value="pl">{t('cvLanguage.pl')}</option>
              <option value="en">{t('cvLanguage.en')}</option>
            </select>
          ))}
        </div>
        {field('notes', t('field.notes'), (props) => (
          <textarea
            {...props}
            rows={3}
            value={values.notes}
            onChange={(event) => {
              change('notes', event.target.value);
            }}
          />
        ))}
        <button type="submit" className="button-primary w-full" disabled={busy}>
          {busy ? t('action.saving') : t('action.save')}
        </button>
      </form>
      {/* Outside the form: it may hold the sign-in form. */}
      <Problem t={t} result={result} account={account} onSignedIn={onSignedIn} />
    </div>
  );
}

interface InputProps {
  id: string;
  'aria-invalid': true | undefined;
  'aria-describedby': string | undefined;
  className: string;
  inputMode?: 'decimal';
  maxLength?: number;
  type?: 'url';
}

function Problem({
  t,
  result,
  account,
  onSignedIn,
}: {
  t: Translate;
  result: SaveResult | null;
  account: AccountState;
  onSignedIn: () => void;
}) {
  if (!result) {
    return null;
  }

  if (result.kind === 'signedOut') {
    return (
      <div className="space-y-3 rounded-md border border-amber-300 p-3">
        <p role="alert" className="text-sm text-amber-900">
          {t('result.signedOut')}
        </p>
        <SignIn t={t} account={account} onSignedIn={onSignedIn} />
      </div>
    );
  }

  const message =
    result.kind === 'invalid'
      ? t('result.invalid')
      : result.kind === 'error'
        ? t('result.error', { code: result.code })
        : null;
  return message ? (
    <p role="alert" className="text-sm text-red-700">
      {message}
    </p>
  ) : null;
}

function Done({
  t,
  result,
}: {
  t: Translate;
  result: Extract<SaveResult, { kind: 'saved' | 'queued' | 'duplicate' }>;
}) {
  const offer = result.kind === 'queued' ? null : result.offer;
  const message =
    result.kind === 'saved'
      ? t('result.saved')
      : result.kind === 'queued'
        ? t('result.queued')
        : t('result.duplicate');
  return (
    <div role="status" className="space-y-2 rounded-md border border-slate-200 p-3">
      <p className="font-medium">{message}</p>
      {offer && (
        <a
          className="link"
          href={`${config.webUrl}/offers/${offer.id}`}
          target="_blank"
          rel="noreferrer"
        >
          {t('action.openOffer')}
        </a>
      )}
    </div>
  );
}
