// =====================================================
// EdgeGateway — Undo/Redo via Command Pattern
// Generic undo stack for widget mutations, canvas ops,
// and inspector property changes.
// =====================================================

import { useCallback, useRef, useState } from "react";

// ── Command ────────────────────────────────
export interface Command {
  /** Human-readable label shown in history (e.g. "Move Pump-1") */
  label: string;
  execute(): void; // redo
  undo(): void;
}

// ── Hook ────────────────────────────────
export interface UndoRedoState {
  canUndo: boolean;
  canRedo: boolean;
  /** Last executed command label */
  lastLabel: string | null;
  undoStack: Command[];
  redoStack: Command[];
}

export function useUndoRedo(maxSize = 50) {
  const undoStackRef = useRef<Command[]>([]);
  const redoStackRef = useRef<Command[]>([]);

  const [state, setState] = useState<UndoRedoState>({
    canUndo: false,
    canRedo: false,
    lastLabel: null,
    undoStack: [],
    redoStack: [],
  });

  const updateState = useCallback(() => {
    const undoStack = undoStackRef.current;
    const redoStack = redoStackRef.current;
    setState({
      canUndo: undoStack.length > 0,
      canRedo: redoStack.length > 0,
      lastLabel:
        undoStack.length > 0 ? undoStack[undoStack.length - 1].label : null,
      undoStack: [...undoStack],
      redoStack: [...redoStack],
    });
  }, []);

  // Execute a new command and push it onto the undo stack.
  // Clears the redo stack (standard behaviour).
  const execute = useCallback(
    (cmd: Command) => {
      cmd.execute();
      const undoStack = undoStackRef.current;
      undoStack.push(cmd);
      if (undoStack.length > maxSize) undoStack.shift();
      redoStackRef.current = [];
      updateState();
    },
    [maxSize, updateState],
  );

  const undo = useCallback(() => {
    const undoStack = undoStackRef.current;
    const cmd = undoStack.pop();
    if (!cmd) return;
    cmd.undo();
    redoStackRef.current.push(cmd);
    updateState();
  }, [updateState]);

  const redo = useCallback(() => {
    const redoStack = redoStackRef.current;
    const cmd = redoStack.pop();
    if (!cmd) return;
    cmd.execute();
    undoStackRef.current.push(cmd);
    updateState();
  }, [updateState]);

  const clear = useCallback(() => {
    undoStackRef.current = [];
    redoStackRef.current = [];
    updateState();
  }, [updateState]);

  return { ...state, execute, undo, redo, clear };
}
