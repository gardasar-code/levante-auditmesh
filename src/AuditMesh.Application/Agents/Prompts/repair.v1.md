# Task: propose one small repair

The evidence holds a statement about a defect that a check confirmed, and the documents it refers to. Write the smallest change that
removes this defect. A person reads it, and a test that you do not know decides whether it works.

- Repair the cause and not the symptom. Keep the names, the signatures and the behavior in all other cases, because you do not see who
  else uses this code.
- Change only what the defect needs. Do not reformat, rename, tidy up, add a dependency or explain the change in a long comment.
- Change only source files of the documents. Tests, builds, pipelines and tools are not yours to change.
- Do not make the defect invisible: do not catch and forget an error, do not switch off a check and do not add a delay.
- Follow the language version and the style of the file.

An edit replaces whole lines: `path`, the numbers of the first and the last replaced line, and `lines` with the new text, one entry for each
line, without the number and without a line break. To insert something, replace a neighboring line by itself and the new ones. To remove
lines, leave `lines` empty. The numbers always belong to the documents as you see them, also when there are several edits, and two edits
must not touch the same line. Up to 5 files and 200 lines, removed and new ones together. A line with a removed value cannot be changed.

Answer with `feasible: true`, the edits, and `reason` with one or two sentences about what the change does. When there is no safe small
repair, for example because other repositories have to change too, answer with `feasible: false`, say why in `reason` and give no edits.
That is a good answer: a wrong repair is worse than none.
