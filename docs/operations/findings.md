[Русский](findings.ru.md) | **English**

# Findings

A finding is a defect that an independent check confirmed. The same defect stays one finding: its identity is the rule and the symbol in the
code. Lines, words and severity can change.

| State | Meaning |
|---|---|
| Open | Confirmed |
| Resolved | The current source was checked for exactly this defect and contradicts it. The portal says what is known: *repaired* (the files changed since the confirmation), *refuted* (they did not, so nobody repaired anything and one of the two checks was wrong) or *code removed* |
| Regressed | Was resolved and was confirmed again |
| Accepted risk, suppressed | Decided by a person, until a date if there is one |
| False positive | Decided by a person |

- **Confirmed is not reproduced.** `reproduced` is true when a [regression test](tests.md) fails because of the defect. Otherwise
  one agent found it and an independent check agreed after reading the code: nothing was executed. Then make sure that the trigger is possible and read the
  assumptions before you repair anything. `confidence` is the judgment of the check and not a probability.
- **Silence closes nothing.** If a run does not mention a finding, could not check it or did not reach it, the finding stays open. The date of
  the last check shows how old the knowledge is.
- If the code was removed, the finding is resolved only when everything of the same profile in the repository was checked.
- Nobody can mark a finding as resolved by hand. Fix the code and start a run.
- A full run checks all open findings again, an incremental one those whose files changed since
  they were last looked at, also resolved ones. At most `limits.maxUnits` are checked in one run, the longest unchecked first. The tab
  "Coverage" names the files of the others, the audit is partial, and the next one goes on with them.
- Agreeing is a decision, too: the finding stays open, and `decided=false` lists those nobody has looked at.
  `decision.kind` tells it (`defect`) from opening a finding again (`reopened`).
- `endsBefore` lists accepted risks and suppressions that end before a moment. One that has ended is opened again by the next audit, not by the clock.
- Every decision needs a reason. The history keeps who decided and when, and is never rewritten.
- After a type or a file is renamed, the finding stays the same if its lines did not change. After a method is renamed, a new finding is
  created.
