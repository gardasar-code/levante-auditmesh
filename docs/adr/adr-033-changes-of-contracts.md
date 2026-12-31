# ADR-033. A program compares the descriptions of a contract

**Status:** Accepted for implementation, 2026-12-31. Adds to [ADR-005](adr-005-snapshots-and-graph.md).

## Context

The graph knew routes, but nothing about their content, and gRPC and Kafka only from the settings. Whether a change breaks a consumer was left to
an agent alone. Many repositories hold a description of the contract: OpenAPI, AsyncAPI, `.proto`, a schema of a registry. Two versions of it can
be compared without a model, and the answer can be repeated.

## Options

- **Who compares.** An existing tool per format in the sandbox, or our own rules. Chosen: our own. The tools need several runtimes, answer in
  different words and some of them load references from the network. The rules needed here are few.
- **What is compared.** Files as texts, the whole schema, or what one operation really uses. Chosen: every operation, service and topic with
  everything it refers to. A change in another part of the same file does not concern the consumer.
- **With what.** The last published version, the earlier commit, or the copy of the consumer. Chosen: the last two. Both are fixed commits. What
  was published where is not known from a repository.
- **What a difference is.** A finding, or a fact. Chosen: a fact. Nobody knows from a description whether the consumer reads the field.
- **What to do with the unknown.** Leave it out, or name it. Chosen: name it. A part that is not understood makes the result `unknown`.
- **How a topic gets its name.** Every text that looks like one, or only texts and constants at a known call. Chosen: the second. A name from a
  configuration stays visible as an expression.

## Decision

1. Readers turn OpenAPI 3, AsyncAPI 2 and 3, JSON Schema, Avro and `.proto` files into the same list of elements. Nothing is executed, no reference
   leaves the file and size, depth and number of elements are limited.
2. The direction decides. A new required field breaks a request and is harmless in an answer. A value that can be null is the opposite.
3. JSON and Avro elements are matched by name, Protobuf by number. Avro follows its rules for defaults and promotions.
4. The result is `unchanged`, `compatible`, `unknown` or `breaking`. Without two descriptions it is `notCompared`, which is not the same as compatible.
5. A comparison names repository, commit, file, line, git id and version of both sides. It is a pure function of the two files.
6. Only runs with a baseline compare with an earlier commit. The copy of the consumer is compared in every run.
7. A contract that was described and is neither described nor offered now is a break. When the code still offers it, only the description is gone.
8. A service is linked by its name with its package. A topic, like a route, needs an entry in `relationships` to become a strong link.
9. A description in the repository of a consumer is a copy and not an offer.
10. Several files that describe the same contract, a missing version and a missing schema are named at the link. In a schema registry layout the file
    with the highest version counts.
11. An older schema does not protect a consumer of events: they arrive without an upgrade. An older package does.
12. The agent gets the differences with the link, the verifier does not. A break is looked at first.
13. A description that cannot be read is a gap in the coverage.

## Consequences

- The rules are stricter than some projects need. They speak about a consumer that follows the description closely.
- The prompt for contracts has a new version, so links that were already checked are checked once more.
- A repository without descriptions gets links and no comparison.

## Revisit when

The rules call many harmless changes breaking, or schemas are only in a registry and not in a repository.
