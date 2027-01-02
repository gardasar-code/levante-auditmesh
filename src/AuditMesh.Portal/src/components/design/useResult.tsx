'use client';

import { useEffect, useRef, useState } from 'react';
import Alert from '@mui/material/Alert';

/** Says what an action did. What was pressed is often gone afterwards, so the focus goes to the message and not to the start of the page. */
export function useResult() {
  const [message, setMessage] = useState<{ text: string } | null>(null);
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (message) {
      box.current?.focus();
    }
  }, [message]);
  // A new object every time: the same words twice are two results.
  const tell = (text: string | null) => setMessage(text === null ? null : { text });
  const result = (
    <div role="status">
      {message ? (
        <Alert ref={box} tabIndex={-1} severity="success" onClose={() => setMessage(null)}>
          {message.text}
        </Alert>
      ) : null}
    </div>
  );
  return { result, tell };
}
