[Русский](alerts.ru.md) | **English**

# Results of static analysis tools

Your linter or scanner can show the agents where to look. The pipeline uploads its result, and the next audit uses it. **An alert is a hint and
never a finding:** an agent has to show the defect in the code, and a second one has to confirm it without seeing the alert.

AuditMesh runs no tool and contains none. You need a tool that writes SARIF 2.1.0.

> Tested with synthetic files. Nobody has uploaded the result of a real tool yet.

## Turn it on

1. Add a source to the [settings](settings.md):

   ```yaml
   alertSources:
     - id: ci
       enabled: true
       repositories: [orders-api]
       tools: [example-lint]     # runs[].tool.driver.name in the file
   ```

2. Create a token with the role `Operator` for these repositories only ([Access](access.md)). It can also start audits there, so keep it as a
   secret of the pipeline.
3. Upload the file after the tool has run:

   ```bash
   curl --fail-with-body --data-binary @result.sarif \
     -H "Authorization: Bearer $AUDITMESH_TOKEN" -H "Content-Type: application/sarif+json" \
     -H "Idempotency-Key: $PIPELINE_ID-lint" \
     "https://auditmesh.example/api/v1/workspaces/shop/alerts?source=ci&repository=orders-api&commit=$COMMIT"
   ```

   `commit` is the full id. If the tool writes absolute paths, add `&root=` with the directory of the checkout.

An upload starts no audit.

| Answer | Meaning |
|---|---|
| 200 | Accepted. `imports` has the numbers for each tool |
| 422 | Refused. `reason` says why. Nothing is used |
| 409 | The key was used for another file |
| 413 | Larger than 10 MB |

`GET /api/v1/workspaces/{workspace}/alerts` lists all uploads, refused ones included.

## What is refused

- a source or tool the settings do not name, or a source that is switched off;
- another format, more than 20 runs or 20,000 results;
- a file about another commit (`versionControlProvenance`) or of a tool that says it has failed;
- the own reports of AuditMesh.

A file with several tools is judged tool by tool.

## What an audit uses

| Number | Meaning |
|---|---|
| Used | The file is unchanged since the commit of the tool. The agents saw the alert, if it fitted |
| At a finding | It is at the lines of a finding of this audit. **The others are neither confirmed nor refuted** |
| File has changed | Not used: the lines can mean something else now. Upload a newer result |
| In files not analyzed | Tests, generated files, other languages, wrong paths |

They are in the tab "Coverage" of an audit and in its report. If all alerts are outside, check `root` and the paths in the file.

## Before you approve a tool

- **License.** The terms of some tools and rule sets limit the use for private code or in other products. Check them: you run the tool, not AuditMesh.
- **Texts.** The texts of the alerts go to the model provider together with the code. Snippets and data flows are not taken over.
- **Costs.** A new alert about unchanged code leads to one more check of its unit. Start with rules you trust.

## Good to know

- One source holds one result of a tool for a commit: a newer upload replaces it. If a tool runs once for each language, put the runs into one
  file or use a source for each.
- Suppressed results, those marked as absent and those that are only information are ignored. Results without a line are not usable.
- Results are stored as evidence files and expire like them. Every audit that uses one starts its time again.

Why it is so: [ADR-032](../adr/adr-032-static-analysis-alerts.md).
