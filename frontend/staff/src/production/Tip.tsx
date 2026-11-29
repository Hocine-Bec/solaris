import { useRef, useState, type ReactNode } from 'react';

/**
 * The charts' tooltips: anything inside with a `data-tip` shows it next to the pointer. The same numbers are in each
 * chart's words or table, so nothing depends on hovering.
 */
export function TipArea({ children, className }: { children: ReactNode; className?: string }) {
  const [tip, setTip] = useState<{ text: string; x: number; y: number } | null>(null);
  const last = useRef<string | null>(null);
  return (
    <div
      className={className}
      onPointerOver={e => {
        const text = (e.target as Element).closest('[data-tip]')?.getAttribute('data-tip') ?? null;
        last.current = text;
        setTip(text ? { text, x: e.clientX, y: e.clientY } : null);
      }}
      onPointerMove={e => { if (last.current) setTip({ text: last.current, x: e.clientX, y: e.clientY }); }}
      onPointerLeave={() => { last.current = null; setTip(null); }}
    >
      {children}
      <div className={`p-tip${tip ? ' on' : ''}`} role="presentation" style={tip ? { left: tip.x, top: tip.y } : undefined}>{tip?.text}</div>
    </div>
  );
}
