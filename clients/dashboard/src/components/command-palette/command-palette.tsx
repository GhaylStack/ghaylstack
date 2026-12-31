import {
  createContext,
  lazy,
  type ReactNode,
  Suspense,
  useCallback,
  useContext,
  useLayoutEffect,
  useMemo,
  useState,
} from 'react';

import { Busy } from '../shared';

type PaletteControls = {
  open: boolean;
  setOpen: (open: boolean) => void;
  toggle: () => void;
};

const PaletteContext = createContext<PaletteControls | null>(null);

export function useCommandPalette(): PaletteControls {
  const controls = useContext(PaletteContext);
  if (controls === null) {
    throw new Error('useCommandPalette requires a CommandPaletteProvider');
  }
  return controls;
}

export function CommandPaletteProvider({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false);
  const toggle = useCallback(() => {
    setOpen(previous => !previous);
  }, []);

  useLayoutEffect(() => {
    function handleShortcut(event: KeyboardEvent) {
      if (!event.ctrlKey && !event.metaKey) return;
      if (event.key !== 'k' && event.key !== 'K') return;

      if (event.cancelable) event.preventDefault();
      toggle();
    }

    window.addEventListener('keydown', handleShortcut);
    return () => window.removeEventListener('keydown', handleShortcut);
  }, [toggle]);

  const controls = useMemo(() => ({ open, setOpen, toggle }), [open, toggle]);
  return <PaletteContext.Provider value={controls}>{children}</PaletteContext.Provider>;
}

const DeferredDialog = lazy(async () => {
  const { loadNamespaces } = await import('@/i18n');
  await loadNamespaces(['commandPalette']);
  const { CommandPaletteDialog } = await import('./command-palette-dialog');
  return { default: CommandPaletteDialog };
});

export function CommandPaletteRoot() {
  const { open, setOpen } = useCommandPalette();
  if (!open) return null;

  // Closing removes both the pending status and any dialog-local search state.
  return (
    <Suspense fallback={<Busy />}>
      <DeferredDialog open={open} onOpenChange={setOpen} />
    </Suspense>
  );
}
