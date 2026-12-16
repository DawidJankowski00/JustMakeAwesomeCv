import { useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import { AddSkill } from './AddSkill';
import { useAddSkill, type UserSkill } from './api';
import { skillToRow } from './skills';

/** Finds a skill and adds it to the list, saved at once (the overview and the Skills section). */
export function QuickAddSkill({
  skills,
  inputId,
  disabled = false,
}: {
  skills: UserSkill[];
  inputId: string;
  disabled?: boolean;
}) {
  const { t } = useTranslation();
  const [message, setMessage] = useState('');
  const addSkill = useAddSkill();

  return (
    <div>
      <AddSkill
        rows={skills.map(skillToRow)}
        inputId={inputId}
        disabled={disabled || addSkill.isPending}
        onAdd={(row) => {
          setMessage('');
          addSkill.mutate(row, {
            onSuccess: ({ added, name }) => {
              setMessage(
                t(added ? 'profile.overview.added' : 'profile.overview.alreadyThere', { name }),
              );
            },
            onError: (error) => {
              setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
            },
          });
        }}
      />
      <p role="status" className={message ? 'mt-2 text-sm text-slate-700' : 'sr-only'}>
        {message}
      </p>
    </div>
  );
}
