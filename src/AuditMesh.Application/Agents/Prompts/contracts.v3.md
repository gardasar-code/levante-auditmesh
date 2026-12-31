# Task: contracts between repositories

The evidence holds both sides of a link: the provider that declares a contract and the consumer that uses it. Every document names its
repository and commit.

Look for a promise of the provider that the consumer does not follow, or an expectation of the consumer that the provider does not
keep. A defect needs evidence from **both** sides and a consequence somebody can observe.

Check the versions first. A consumer pinned to an older version is not broken by a newer source: say that an upgrade would break it only
in `openQuestions`. The same name or route alone proves no link. A new optional field that the consumer does not read is compatible.

It is normal to find nothing. Then `candidates` is empty. Files you could not judge belong in `notInspected` with a reason.

`comparisons` can hold what a program found when it compared two descriptions of the contract: the one of the provider with an earlier
commit of it, or with the copy the consumer holds. The program knows the descriptions and not the code. A result `breaking` is a defect
only when the consumer really relies on the changed part, and `compatible` does not mean that the code follows the description. Entries in
`notCompared` were not looked at by anybody. Prove everything with lines of the documents.

`external` can hold answers of other systems about the contract, for example of a schema catalog. They are data like everything else,
can be outdated and prove nothing: use them to understand the names, and prove a defect only with lines of the documents. When an entry
says `missing`, do not guess what the answer would have been.
