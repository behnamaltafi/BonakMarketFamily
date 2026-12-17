# Relevance verification corpus (phase 7)

The adjacent JSON is a small **synthetic** fixture, not production data or a claim of measured quality. It uses explicit product IDs, two languages and the existing mapping. Create a disposable test generation with ProductIndexSchema.CreateJson; project the fixture using the same normalized-name and identifier rules as ProductIndexProjection. Refresh before running queries. Never populate a production generation with this fixture.

For each case run ProductCandidateQuery and the actual ProductCandidateReader against ES 8.19. Assert Complete and all expected ordering pairs, required/excluded IDs and the expected first result where given. A result not named in an assertion is not necessarily irrelevant. Scores must be one of the defined ProductMatchTier values and ordered descending; equal scores use ascending product ID. Verify all ordering pairs after each refresh and with multiple shards. Test flags separately (no SKU, no description, no GTIN/MPN, autocomplete) and unsupported native modes.

Evaluate a separate, representative anonymized catalog sample with human-judged relevant IDs, not just these synthetic cases. Compare SQL baseline and smart mode under the same SQL scope and native fields; report top-1 accuracy, MRR@10, nDCG@10, zero-result rate, overflow/fallback rate and P95. Keep explicit sort, availability, price, permissions, counts and paging tests separate. Do not choose production weights based on synthetic data alone.

Additional parser cases: complete empty set; invalid tier score including zero, negative, non-finite or fractional; reversed score order; reversed ID tie; duplicate ID; language/index mismatch; count mismatch; partial shards; 1000 versus 1001; caller cancellation. A failure returns no usable candidates.

No fixture evaluation, build or tests have been executed by this checkpoint.
