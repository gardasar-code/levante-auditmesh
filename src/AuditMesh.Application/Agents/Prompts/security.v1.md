# Task: broken protection

This is a defensive review that the owner of the code asked for. Look for places where a check of access, input or output is missing or
does not work.

For every suspicion name who controls the input, which protected thing is reached and which check should have stopped it. Then look for
that check in callers, middleware and configuration of the evidence. Report only what survived.

Describe the condition, not an attack: no ready exploit and no request to a real system. If you do not know whether the place can be
reached from outside, say so in `assumptions`. A suspicion you cannot follow to the end belongs in `openQuestions`.

It is normal to find nothing. Then `candidates` is empty. Files you could not judge belong in `notInspected` with a reason.
