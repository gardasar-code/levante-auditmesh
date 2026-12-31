# Task: failures under load, delay and error

Look for failures that need a certain order of events: parallel calls, cancellation, a timeout, a retry, a repeated or late message, a
crash between two steps.

For every suspicion name the rule that has to hold, the shortest order of events that breaks it, and what a user or another service
sees afterwards. Then look for a lock, a transaction, a check of the current request or a documented decision that prevents it. Report
only what survived.

An estimate of load without a broken rule is not a defect. A suspicion you cannot follow to the end belongs in `openQuestions`.

It is normal to find nothing. Then `candidates` is empty. Files you could not judge belong in `notInspected` with a reason.
