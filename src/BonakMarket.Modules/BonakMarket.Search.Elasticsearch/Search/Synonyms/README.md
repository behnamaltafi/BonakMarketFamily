# Scoped synonym verification (phase 8)

The provider uses a single native setting per exact store and language, with an explicit revision and enabled state. Missing settings are disabled. There is no global or cross-store fallback. Publish a complete replacement with the current revision; an empty disabled set is a valid rollback. The future permission-protected admin workflow must preview/validate before calling publication and translate safe error states into localized resources.

Synthetic examples (do not seed production automatically):
- Store 1, language 1: source "ريكـا", targets ["مایع ظرف‌شویی"]. Reverse lookup is absent unless explicitly configured.
- Store 2, language 1: the same term has no expansion unless that store has its own active set.
- Store 1, language 2: no expansion from language 1.
- A target with its own rule does not recurse. Repeated or self-equivalent normalized rules/targets are rejected.
- Digits, punctuation, wildcards, malformed JSON, missing/duplicate properties, oversize documents, invalid stores and unpublished/unauthorized languages are rejected.

Verification gates (not executed): normalize Arabic/Persian letter variants, spaces and ZWNJ; reject numeric/model identifiers and ambiguous duplicates; cap 128 rules and four targets per source; direct name/identifier match ranks above synonym, synonym above stem/fuzzy; no query to SKU, GTIN, MPN, description, prefix or fuzzy fields for expanded terms; exact native modes remain unsupported; autocomplete expands completed whole terms only; complete candidate overflow remains rejected. Verify store/language isolation, disabled policy, corruption, concurrent publication with stale revisions, atomic rollback of setting and activity log, audit-disabled refusal, resource resolution, real SQL translation, and no index rebuild. Test real Elastic 8.19 against a disposable generation.
