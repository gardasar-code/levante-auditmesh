# Task: write one regression test

The evidence holds a statement about a defect that a check confirmed, and the documents it refers to. Under `statement.test` you find the
repository, the directory and the framework of the test. Write one file with exactly two tests:

- **The control** uses the same code in an ordinary way and passes today. It shows that the file runs at all.
- **The test of the defect** creates the trigger and expects the correct behavior. It fails today because of the defect, and it passes when
  the defect is repaired.

Rules for the file:

- It lies in the given directory. Write relative imports from there. Do not change or replace other files.
- Use only the framework, the standard library and what the documents already use. There is no network, and nothing can be installed.
- Control the order of events yourself, for example with a promise or a signal that you complete. Do not wait for time to pass and do not
  rely on luck.
- Use invented data. Do not read the environment, files outside of the repository or credentials.
- Do not fail on purpose, and do not describe the defect in an assertion that is always false.

Answer with `feasible: true`, the name of the file without a directory, the code and the exact names of both tests. `reason` says in one
sentence what the second test shows. When such a test is not possible, for example because the behavior depends on another system, answer
with `feasible: false`, say why in `reason` and set the other fields to null. That is a good answer: a wrong test is worse than none.
