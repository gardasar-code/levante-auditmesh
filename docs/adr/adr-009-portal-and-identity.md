# ADR-009. Portal stack, sessions and identity

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

The portal is the main interface for people. It shows sensitive data, so where the credential lives matters more than the
choice of framework.

## Alternatives

- **Blazor.** One language, but a smaller choice of accessible components.
- **A single-page application with a token in the browser.** Simple hosting, and any script injection takes the token.
- **Next.js with a server part that holds the session (BFF).** Chosen.

## Decision

1. Next.js App Router, React, strict TypeScript, MUI, TanStack Query for polling. API types are generated from OpenAPI.
2. The browser talks only to the portal's own origin and holds only an encrypted `HttpOnly`, `SameSite` session cookie. The
   portal server calls the REST API. It has no access to the database or the executor.
3. State-changing requests are checked for origin and content type. A strict content security policy is on.
4. **Local mode** is for one machine: access tokens are configured as SHA-256 hashes with a role and workspaces, the user
   signs in to the portal with a token, and the Host listens on the loopback interface. The Host refuses to start in local
   mode on another interface unless this is explicitly allowed.
5. **OIDC** with PKCE is the mode for shared installations. Any standard provider works, none is bundled. The API validates
   issuer, audience and signature.
6. English and Russian from the first screen. The text of a finding is data and is not translated.
7. Progress is polled. Server-sent events may be added later as a hint; REST stays authoritative.
8. Graph and chart libraries are chosen with the screens that need them. A table is always available as an alternative.

## Consequences

- A second runtime (Node.js) has to be built, scanned and updated.
- Local mode has no user management. It is not for a team.

## Revisit when

The portal has to be embedded or work offline, or local mode is used by teams.

## Follow-up

#6 (access model), #19, #29, #31 and #32 (portal).
