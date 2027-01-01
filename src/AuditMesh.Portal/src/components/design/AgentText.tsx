/** A text of an agent. It stays text: only the font of what stands between single backticks changes. */
export function AgentText({ children }: Readonly<{ children: string }>) {
  return (
    <span lang="en">
      {children.split(/(`[^`\n]+`)/).map((part, index) => (index % 2 === 1 ? <code key={index}>{part.slice(1, -1)}</code> : part))}
    </span>
  );
}
