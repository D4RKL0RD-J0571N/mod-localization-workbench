import { useState } from 'react';
import { Check, Copy } from 'lucide-react';

interface CopyableValueProps {
  value: string;
  label?: string;
  mono?: boolean;
  className?: string;
  title?: string;
}

/** Displays selectable text paired with a one-click copy icon and feedback badge. */
export function CopyableValue({ value, label, mono = true, className = '', title }: CopyableValueProps) {
  const [copied, setCopied] = useState(false);
  if (!value) return null;

  const copy = () => {
    void navigator.clipboard.writeText(value);
    setCopied(true);
    window.setTimeout(() => setCopied(false), 1200);
  };

  return (
    <span className={`copyable-wrap ${className}`} title={title ?? value}>
      <span className={`copyable-text ${mono ? 'mono' : ''}`}>{label ?? value}</span>
      <button
        type="button"
        className="copy-chip-btn"
        onClick={(e) => { e.stopPropagation(); copy(); }}
        title={`Copy: ${value}`}
        aria-label={`Copy ${value}`}
      >
        {copied ? <Check size={11} color="#4ade80" /> : <Copy size={11} />}
      </button>
    </span>
  );
}
