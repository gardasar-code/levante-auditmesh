# ADR-039. Questions and answers of agents for administrators

**Status:** Accepted for implementation, 2027-01-02. Changes point 7 of [ADR-011](adr-011-evidence-identity-retention.md).

## Context

AuditMesh kept only hashes of what an agent was asked and nothing of what it answered. When a model answers badly, or a statement is
disputed, nobody can see why. Trials with local models needed changed code to find out.

The texts are the most sensitive ones of an installation: they contain source code, and the answer was checked by nobody.

## Options

- **A. Keep nothing.** Safe, and a wrong answer stays a riddle.
- **B. Write them to the log.** Rejected: logs leave the installation, have other readers and no end of their own.
- **C. Keep them always.** Rejected: most installations never look at them.
- **D. Keep them when the installation asks for it, for a short time, for administrators.** Chosen.

## Decision

1. `Retention:ExchangeDays` switches it on, from 1 to 30 days. The default is 0: nothing is kept.
2. One call makes one file in the artifact storage: the instructions, the evidence and the answer as it came, also when the answer could not be
   used. A call that never reached the agent makes none.
3. `Redactor` goes over the three texts before they are written. It is the last line of defense, not a promise.
4. Reading needs the right to administer and access to every repository of the audit. The address of the file does not open it anywhere
   else. MCP does not offer it: a program would hand the texts to another model.
5. The file expires like other files: the row stays, and the API answers `410`.
6. When it cannot be stored, the audit goes on. The trace gets the event `exchange.lost` with the kind of the error, and the call says that nothing
   was kept.
7. Logs, metrics, traces and reports still contain none of these texts.

## Consequences

- A backup made in the meantime contains the files. It has its own life.
- Switching it off stops new files. Those that exist stay until their time is over.
- Reading is not in the audit trail, like every other reading.

## Revisit when

- somebody has to prove who has read what: then reading needs a record of its own;
- a team needs it for some repositories only.
