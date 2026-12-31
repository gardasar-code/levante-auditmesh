# Task: wrong results

Look for places where the code gives a wrong result for input or state that can really occur.

For every suspicion name an allowed input, follow it through the code to the wrong result, and say what the right one would be. Then
try to prove yourself wrong: look for a check, a caller or a type that makes the input impossible. Report only what survived.

Style, naming, architecture, unused code and missing tests are not defects. A suspicion you cannot follow to the end belongs in
`openQuestions`.

It is normal to find nothing. Then `candidates` is empty. Files you could not judge belong in `notInspected` with a reason.
