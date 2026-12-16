import { useRef } from 'react';

/**
 * Tells whether a list was last used with the keyboard. A choice made with the mouse is final and is saved at once; on
 * the keyboard every arrow changes a closed list, so there the choice waits for a button.
 */
export function useKeyboardChoice() {
  const keyboard = useRef(false);
  return {
    listeners: {
      onKeyDown: () => {
        keyboard.current = true;
      },
      onPointerDown: () => {
        keyboard.current = false;
      },
    },
    byKeyboard: () => keyboard.current,
  };
}
