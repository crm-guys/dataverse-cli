# Bugs and missing features

A **bug** is `dv` failing in a way the error table in SKILL.md does not explain: a crash, a wrong result, an error contradicting its own `--help`.

A **missing feature** is a task `dv` has no command or option for. Before calling it missing:

1. Update a global install (see Installing in SKILL.md) and check `dv --help` and the closest command's `--help` again.
2. Read the roadmap, https://github.com/crm-guys/dataverse-cli/blob/main/docs/roadmap.md. Planned: tell the user in which phase. Out of scope: tell the user, name the tool the roadmap points to, and draft no issue.
3. Finish the task another way where there is one (`pac`, the maker portal, `dv record` against the Web API) and call it a workaround.

For either, offer to draft an issue. When `gh` is installed, look for an existing one first: `gh issue list --repo crm-guys/dataverse-cli --state all --search "<keywords>"`; a match gets a link and, if the user wants, a comment draft instead. Draft it field by field in the issue form:

| Kind | Form | Filed at |
|---|---|---|
| Bug | https://github.com/crm-guys/dataverse-cli/blob/main/.github/ISSUE_TEMPLATE/bug.yml | https://github.com/crm-guys/dataverse-cli/issues/new?template=bug.yml |
| Feature | https://github.com/crm-guys/dataverse-cli/blob/main/.github/ISSUE_TEMPLATE/feature.yml | https://github.com/crm-guys/dataverse-cli/issues/new?template=feature.yml |

The repository is public: replace environment URLs, tenant and client IDs, names and record data with placeholders before showing the draft. The user files the issue. A security problem, such as a token or secret written where it should not be, goes to a private report instead: https://github.com/crm-guys/dataverse-cli/security/advisories/new
