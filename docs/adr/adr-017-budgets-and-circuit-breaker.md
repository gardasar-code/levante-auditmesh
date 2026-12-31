# ADR-017. A call is reserved before it is made, and a refusal of a provider stops everybody

Status: accepted, [#26](https://github.com/gardasar-code/levante-auditmesh/issues/26). 31 December 2026. Extends
[ADR-004](adr-004-postgresql-queue-and-quartz.md) and [ADR-006](adr-006-agent-providers.md).

## Context

Calls run in parallel in several workers. A limit that is checked after a call is passed by all calls that started together. A provider
that is out of quota answers every call with the same refusal. The usage of a call is known only afterwards, sometimes never, and
subscriptions and contracts have no price per call.

## Alternatives

- **Sum up the usage after each call.** Simple, and the limit is a wish.
- **A limit in money.** Needs price lists that are out of date the day after and wrong for most contracts.
- **A rate limiter and a breaker in memory.** Forgets everything at a restart, and every process has its own.
- **Another provider when the first refuses.** Would send source code to a company nobody chose for it, and would go around a limit.
- **A reservation in PostgreSQL, a state per provider in the same place.** Chosen.

## Decision

1. The row of a call is written before the call, under one lock, with an upper estimate of its tokens. It is refused when the sum passes a
   limit. After the call the reported usage replaces the estimate. Without a report the estimate stays, also after a crash.
2. A run has a budget of calls and tokens in the settings. The analysis can use 70 % of it, so that found candidates can still be checked.
   Units that do not fit are left for the next run, which begins with them.
3. A provider has limits of the installation: parallel calls, calls and tokens per day (UTC).
4. The estimate serves only the limits. The API, the report and the portal show reported tokens, "unknown", and the estimate in a place of
   its own. There are no prices.
5. Quota and rate limit hold all calls of the provider back until the named moment, or for a growing pause. Five outages in a row do the
   same. Afterwards one call tries. A refused account waits for an operator, who resumes a run.
6. Tasks that wait because of a limit lose no attempt. A call that failed with an outage or a timeout loses one: the question itself can
   be the reason.
7. The settings name the agents per profile and for the check. A request can choose only among those. The choice is stored in the run.
   There is no automatic change of the provider.

## Consequences

- The estimate is high, so a run can end before its budget is really used.
- One lock orders the starts of all calls. They take minutes, so it does not matter.
- Limits of the provider itself stay necessary: this installation does not see other users of the account.

## Revisit when

Real use shows the estimate to be far off, or several installations share one account.
