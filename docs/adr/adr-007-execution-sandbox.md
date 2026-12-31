# ADR-007. Execution sandbox and egress

Status: accepted, [#2](https://github.com/gardasar-code/levante-auditmesh/issues/2). 31 December 2026.

## Context

An agent with a shell can read everything its process can read. Instructions in a prompt do not change that. Building and
testing the analyzed code executes that code.

## Alternatives

- **Rely on the agent's own sandbox.** Useful as a second layer, but differs per vendor and version.
- **Containers started by the control plane.** Gives the API process control over the host.
- **A separate broker with fixed recipes and disposable containers.** Chosen.

## Decision

1. Three isolated workloads: git fetch (git credential, no model), analysis (one provider credential, egress only to that
   provider), tests (no credentials, no network).
2. The broker accepts a job of a known type with snapshot and policy identifiers. It does not accept an image, a mount, a
   command or a URL from the caller.
3. Containers run as non-root with a read-only root file system and source, all capabilities dropped, no new privileges, a
   seccomp profile and limits on CPU, memory, processes, disk and time.
4. The container runtime socket is available to the broker only.
5. Outgoing connections go through an allowlist that checks the resolved address and every redirect. Link-local, metadata
   and private ranges are blocked unless a host is explicitly approved.
6. **Fail closed.** If isolation cannot be established, the job is refused and the run becomes blocked. There is no fallback
   to running on the host.

## Consequences

- Access to a container runtime is close to root on the host. The broker must stay small, and a serious installation should
  run it on a dedicated machine or on a rootless runtime.
- Real agents are impossible before #22. This is intended.

## Revisit when

A stronger runtime (gVisor, microVM) is needed, or Compose stops being the target.

## Follow-up

#22 (broker and analysis), #25 (tests), #33 (deployment).
