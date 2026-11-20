import {
  DndContext,
  KeyboardSensor,
  PointerSensor,
  useDraggable,
  useDroppable,
  useSensor,
  useSensors,
  type Announcements,
  type DragEndEvent,
  type KeyboardCoordinateGetter,
} from '@dnd-kit/core';
import { CSS } from '@dnd-kit/utilities';
import { Link } from '@tanstack/react-router';
import { useCallback, useEffect, useRef, useState } from 'react';
import { useTranslation } from 'react-i18next';
import { errorKey } from '../../shared/api';
import {
  useAllOffers,
  useChangeStage,
  useStages,
  type OfferSummary,
  type Stage,
  type StageId,
} from './api';
import { OffersHeader } from './components';
import { buttonClass, useOfferShortcuts, useSalary, useStageLabel } from './hooks';

/** Left and right arrows move the picked-up card to the previous or next stage column. */
const toNeighbourColumn: KeyboardCoordinateGetter = (event, { context }) => {
  const step = event.code === 'ArrowRight' ? 1 : event.code === 'ArrowLeft' ? -1 : 0;
  if (step === 0) {
    return undefined;
  }

  event.preventDefault();
  const { droppableContainers, droppableRects, over, active } = context;
  const columns = droppableContainers
    .getEnabled()
    .map((container) => ({ id: container.id, rect: droppableRects.get(container.id) }))
    .filter((column): column is { id: string | number; rect: NonNullable<typeof column.rect> } =>
      Boolean(column.rect),
    )
    .sort((a, b) => a.rect.left - b.rect.left);
  const startStage = (active?.data.current as { offer?: OfferSummary } | undefined)?.offer?.stage;
  const index = columns.findIndex((column) => column.id === (over?.id ?? startStage));
  const next = columns[index + step];
  return next ? { x: next.rect.left + 12, y: next.rect.top + 48 } : undefined;
};

/** Asks a card to take the keyboard focus (after it moved to another column and was mounted anew). */
interface FocusRequest {
  target: { id: string; stage: StageId } | null;
  done: () => void;
}

function OfferCard({ offer, focus }: { offer: OfferSummary; focus: FocusRequest }) {
  const { t } = useTranslation();
  const salary = useSalary();
  const { attributes, listeners, setNodeRef, setActivatorNodeRef, transform, isDragging } =
    useDraggable({ id: offer.id, data: { offer } });
  const handle = useRef<HTMLButtonElement | null>(null);
  const { target, done } = focus;
  // Only once the card shows in its new column (the cache update is asynchronous).
  const focusHere = target?.id === offer.id && target.stage === offer.stage;

  useEffect(() => {
    if (focusHere) {
      handle.current?.focus();
      done();
    }
  }, [focusHere, done]);

  // The handle is the only draggable control, so the link stays a plain link (no nested controls).
  return (
    <li
      ref={setNodeRef}
      style={{ transform: CSS.Translate.toString(transform) }}
      className={`flex gap-2 rounded-lg border border-slate-200 bg-white p-3 shadow-sm ${isDragging ? 'relative z-10 shadow-lg' : ''}`}
    >
      <button
        ref={(node) => {
          setActivatorNodeRef(node);
          handle.current = node;
        }}
        type="button"
        className="-my-1 -ml-1 cursor-grab touch-none self-start rounded px-1 text-lg leading-none text-slate-500 hover:bg-slate-100 focus-visible:outline-2 focus-visible:outline-blue-600"
        {...attributes}
        {...listeners}
        aria-label={t('board.move', { title: offer.title })}
      >
        <span aria-hidden="true">⠿</span>
      </button>
      <div className="min-w-0">
        <Link
          to="/offers/$offerId"
          params={{ offerId: offer.id }}
          className="font-medium text-blue-700 underline"
        >
          {offer.title}
        </Link>
        <p className="text-sm text-slate-700">{offer.company}</p>
        {salary(offer) && <p className="mt-1 text-xs text-slate-600">{salary(offer)}</p>}
      </div>
    </li>
  );
}

function Column({
  stage,
  label,
  offers,
  focus,
}: {
  stage: Stage;
  label: string;
  offers: OfferSummary[];
  focus: FocusRequest;
}) {
  const { t } = useTranslation();
  const { setNodeRef, isOver } = useDroppable({ id: stage.id, data: { label } });

  return (
    <section
      ref={setNodeRef}
      aria-label={label}
      className={`flex w-64 shrink-0 flex-col rounded-xl border p-3 ${isOver ? 'border-blue-600 bg-blue-50' : 'border-slate-200 bg-slate-100'}`}
    >
      <h2 className="mb-3 flex items-center gap-2 font-semibold">
        <span
          aria-hidden="true"
          className="inline-block size-3 rounded-full"
          style={{ backgroundColor: stage.color }}
        />
        {label}
        <span className="ml-auto rounded-full bg-white px-2 text-xs text-slate-600">
          {offers.length}
        </span>
      </h2>
      {offers.length === 0 ? (
        <p className="text-sm text-slate-600">{t('board.empty')}</p>
      ) : (
        <ul className="grid gap-2">
          {offers.map((offer) => (
            <OfferCard key={offer.id} offer={offer} focus={focus} />
          ))}
        </ul>
      )}
    </section>
  );
}

/** Offers as a Kanban board: drag a card (or move it with the keyboard) to change its stage. */
export function BoardPage() {
  const { t } = useTranslation();
  const stages = useStages();
  const stageLabel = useStageLabel(stages.data);
  const offers = useAllOffers();
  const changeStage = useChangeStage();
  const [message, setMessage] = useState('');
  // The moved card is mounted again in its new column: give the focus back to its handle.
  const [focusTarget, setFocusTarget] = useState<FocusRequest['target']>(null);
  const focusDone = useCallback(() => {
    setFocusTarget(null);
  }, []);
  const focus = { target: focusTarget, done: focusDone };
  const sensors = useSensors(
    // A short distance keeps clicks on the card's link working.
    useSensor(PointerSensor, { activationConstraint: { distance: 6 } }),
    useSensor(KeyboardSensor, { coordinateGetter: toNeighbourColumn }),
  );
  useOfferShortcuts();

  const titleOf = (id: string | number) =>
    offers.data?.find((offer) => offer.id === id)?.title ?? '';
  const stageOf = (id: string | number | undefined) =>
    id === undefined ? '' : stageLabel(String(id) as StageId);
  const announcements: Announcements = {
    onDragStart: ({ active }) => t('board.pickedUp', { title: titleOf(active.id) }),
    onDragOver: ({ active, over }) =>
      over ? t('board.over', { title: titleOf(active.id), stage: stageOf(over.id) }) : undefined,
    onDragEnd: ({ active, over }) =>
      over
        ? t('board.dropped', { title: titleOf(active.id), stage: stageOf(over.id) })
        : t('board.cancelled', { title: titleOf(active.id) }),
    onDragCancel: ({ active }) => t('board.cancelled', { title: titleOf(active.id) }),
  };

  const onDragEnd = ({ active, over }: DragEndEvent) => {
    const offer = offers.data?.find((item) => item.id === active.id);
    const stage = over?.id as StageId | undefined;
    if (!offer || !stage || stage === offer.stage) {
      return;
    }

    setFocusTarget({ id: offer.id, stage });
    // mutateAsync: each move reports its own failure, also when several overlap.
    changeStage.mutateAsync({ id: offer.id, stage }).catch((error: unknown) => {
      setMessage(t(errorKey(error), { defaultValue: t('error.unknown') }));
    });
  };

  return (
    <>
      <OffersHeader view="board" />
      <p className="mb-4 text-sm text-slate-600">{t('board.instructions')}</p>
      <p
        role="status"
        className={message ? 'mb-4 rounded-md bg-red-50 p-3 text-red-800' : 'sr-only'}
      >
        {message}
      </p>
      {(offers.isPending || stages.isPending) && <p aria-busy="true">{t('cvs.loading')}</p>}
      {offers.isError && (
        <div role="alert" className="rounded-md bg-red-50 p-4 text-red-800">
          <p>{t(errorKey(offers.error), { defaultValue: t('error.unknown') })}</p>
          <button
            type="button"
            className={`${buttonClass} mt-3`}
            onClick={() => void offers.refetch()}
          >
            {t('cvs.retry')}
          </button>
        </div>
      )}
      {offers.data && stages.data && (
        <DndContext
          sensors={sensors}
          onDragEnd={onDragEnd}
          accessibility={{
            announcements,
            screenReaderInstructions: { draggable: t('board.instructions') },
          }}
        >
          <div
            className="flex gap-4 overflow-x-auto pb-4"
            role="group"
            aria-label={t('board.title')}
          >
            {stages.data.map((stage) => (
              <Column
                key={stage.id}
                stage={stage}
                label={stageLabel(stage.id)}
                offers={offers.data.filter((offer) => offer.stage === stage.id)}
                focus={focus}
              />
            ))}
          </div>
        </DndContext>
      )}
    </>
  );
}
