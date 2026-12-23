# redaction-spec §8: case-to-test traceability (WI-R3a)

Every numbered case in `docs/security/redaction-spec.md` §8 has exactly one row in the case table.
`TraceabilityTests` enforces this table. A §8 case with no row fails the build, and so does a row for a
case that does not exist, an unknown status, a test reference that resolves to no test method, a
skipped row whose test is not skipped for the named WI, and a `Spec/` test that no row references.

Statuses:

- `implemented`: covered by WI-R1's tests. WI-R3a found no gap that a mutant could show.
- `gap-filled`: WI-R1's tests plus WI-R3a tests under `Spec/`. Each WI-R3a test kills a mutant that
  survives every WI-R1 test (mutation table below; retro RA-1).
- `pending-WI-R2`: needs a WI-R2 detector. WI-R3b writes these against Galadriel's contract commit
  (design review c31282c6; RA-6).
- `skipped-WI-08` / `skipped-WI-09`: written now and skipped until that WI delivers the components
  they drive.

A test reference is `` `Class.Method` ``. Several references in a cell are separated by `<br>`.

## Case table

| Case | Clause | Status | Tests |
|---|---|---|---|
| 1 | PEM key across 27 lines in a `+` hunk | implemented | `PrivateKeyTests.Case01_pem_key_across_27_lines_in_an_added_hunk_becomes_one_placeholder_per_line`<br>`PrivateKeyTests.Case01_negative_public_key_and_certificate_blocks_are_not_private_keys`<br>`PrivateKeyTests.Case01_leading_whitespace_is_kept_on_block_lines` |
| 2 | PEM key without END: redacted to the hunk boundary | gap-filled | `PrivateKeyTests.Case02_pem_key_without_end_marker_is_redacted_to_the_hunk_boundary`<br>`PrivateKeyTests.Case02_pem_key_without_end_marker_in_a_file_is_redacted_to_the_end_of_the_file`<br>`PrivateKeyTests.Case02_pem_key_without_end_marker_stops_at_200_lines`<br>`PrivateKeyGapTests.Case02_removed_side_key_without_end_marker_stops_at_its_hunk_boundary` |
| 3 | PEM key as an escaped single-line JSON string | implemented | `PrivateKeyTests.Case03_pem_key_as_escaped_single_line_json_string_is_redacted_between_the_markers`<br>`PrivateKeyTests.Case03_escaped_key_without_end_marker_keeps_the_inline_span_and_redacts_the_following_lines_to_the_boundary`<br>`PrivateKeyTests.Case03_escaped_key_without_end_marker_stops_at_200_lines`<br>`PrivateKeyTests.B1_csharp_concatenated_key_in_a_file_is_redacted_on_every_line`<br>`PrivateKeyTests.B1_csharp_concatenated_key_in_a_diff_is_redacted_on_every_line`<br>`PrivateKeyTests.B1_wrapped_json_key_in_a_file_is_redacted_on_every_line`<br>`PrivateKeyTests.B1_wrapped_json_key_in_a_diff_is_redacted_on_every_line`<br>`PrivateKeyTests.B1_a_second_escaped_key_opened_on_the_end_line_of_the_first_is_also_a_block` |
| 4 | JWT; negative: short segments | gap-filled | `ProviderTokenTests.Case04_jwt_in_a_csharp_string_is_redacted`<br>`ProviderTokenTests.Case04_negative_eyJ_with_short_segments_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case04_negative_second_segment_of_nine_characters_is_not_a_jwt`<br>`DetectorGapTests.Case04_unsigned_jwt_with_an_empty_third_segment_is_redacted` |
| 5 | `ghp_`, `gho_`, `github_pat_`; negative: `ghp_short` | gap-filled | `ProviderTokenTests.Case05_github_classic_tokens_are_redacted`<br>`ProviderTokenTests.Case05_github_fine_grained_token_is_redacted`<br>`ProviderTokenTests.Case05_negative_short_github_prefix_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case05_github_user_to_server_and_refresh_tokens_are_redacted` |
| 6 | `sk-` and `sk-ant-` in JSON and env-file syntax | implemented | `ProviderTokenTests.Case06_llm_keys_in_json_and_env_file_syntax_are_redacted`<br>`ProviderTokenTests.Case06_negative_short_sk_prefix_is_kept` |
| 7 | Storage connection string | pending-WI-R2 | none (WI-R3b) |
| 8 | Bare 88-character storage key; lockfile negatives | gap-filled | `ProviderTokenTests.Case08_bare_88_character_storage_key_shape_is_redacted`<br>`ProviderTokenTests.Case08_negative_content_hash_in_packages_lock_json_is_kept`<br>`ProviderTokenTests.Case08_negative_sha512_integrity_in_pnpm_lock_yaml_is_kept`<br>`ProviderTokenTests.Case08_negative_integrity_line_rule_applies_outside_lockfiles_too`<br>`ProviderTokenTests.Case08_other_detectors_still_run_on_lockfiles`<br>`ProviderTokenTests.R4_lockfiles_skip_the_storage_key_detector_by_file_name`<br>`ProviderTokenTests.R4_names_that_only_resemble_a_lockfile_are_scanned`<br>`ProviderTokenTests.R4_each_integrity_line_form_skips_the_storage_key_detector_outside_lockfiles`<br>`DetectorGapTests.Case08_storage_key_at_the_start_of_a_line_is_redacted` |
| 9 | SAS URL: only `sig` redacted | implemented | `ProviderTokenTests.Case09_sas_url_redacts_only_the_signature`<br>`ProviderTokenTests.Case09_negative_short_sig_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 10 | Service Bus connection string | pending-WI-R2 | none (WI-R3b) |
| 11 | App Configuration connection string | pending-WI-R2 | none (WI-R3b) |
| 12 | Cosmos connection string | pending-WI-R2 | none (WI-R3b) |
| 13 | SQL connection string (`Password=`, `Pwd=`) | pending-WI-R2 | none (WI-R3b) |
| 14 | Entra client secret in `appsettings.json` and C# | gap-filled | `ProviderTokenTests.Case14_entra_client_secret_is_redacted_in_appsettings_json_and_in_csharp`<br>`ProviderTokenTests.Case14_negative_without_the_digit_before_q_tilde_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case14_entra_secret_at_the_start_of_a_line_is_redacted`<br>`DetectorGapTests.Case14_entra_secret_at_the_end_of_a_line_is_redacted` |
| 15 | Functions `?code=` and `x-functions-key` | gap-filled | `ProviderTokenTests.Case15_function_code_query_and_functions_key_header_are_redacted`<br>`ProviderTokenTests.Case15_negative_short_code_value_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case15_code_after_another_query_parameter_is_redacted`<br>`DetectorGapTests.Case15_code_parameter_is_matched_case_insensitively`<br>`DetectorGapTests.Case15_functions_key_header_in_canonical_capitalisation_is_redacted`<br>`DetectorGapTests.Case15_functions_key_assigned_with_equals_is_redacted` |
| 16 | `Bearer`, `Basic`; negative: short word | implemented | `ProviderTokenTests.Case16_bearer_and_basic_authorization_values_are_redacted`<br>`ProviderTokenTests.Case16_negative_bearer_followed_by_a_short_word_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 17 | URL credentials: password redacted, user kept | implemented | `ProviderTokenTests.Case17_url_credentials_redact_the_password_and_keep_the_user`<br>`ProviderTokenTests.Case17_negative_url_without_credentials_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 18 | Keyword assignment | pending-WI-R2 | none (WI-R3b) |
| 19 | `.pfx` base64 blob: CRITICAL `CERTIFICATE_BLOB` | gap-filled | `ProviderTokenTests.Case19_pfx_base64_blob_assigned_to_pfx_variable_is_critical_certificate_blob`<br>`ProviderTokenTests.Case19_der_blob_without_key_context_is_info_and_still_redacted`<br>`ProviderTokenTests.Case19_long_base64_run_on_a_certificate_line_is_redacted`<br>`ProviderTokenTests.Case19_negative_short_base64_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical`<br>`DetectorGapTests.Case19_each_remaining_line_filter_word_enables_the_base64_run_detector` |
| 20 | Email | pending-WI-R2 | none (WI-R3b) |
| 21 | UK mobile | pending-WI-R2 | none (WI-R3b) |
| 22 | Sort code with context | pending-WI-R2 | none (WI-R3b) |
| 23 | IBAN mod-97 | pending-WI-R2 | none (WI-R3b) |
| 24 | Card PAN Luhn | pending-WI-R2 | none (WI-R3b) |
| 25 | NI number | pending-WI-R2 | none (WI-R3b) |
| 26 | Tenant-id GUID with context | pending-WI-R2 | none (WI-R3b) |
| 27 | `CUSTOM_TERM` denylist | pending-WI-R2 | none (WI-R3b) |
| 28 | Known-public emulator keys: INFO `KNOWN_PUBLIC` | pending-WI-R2 | none (WI-R3b) |
| 29 | File exclusion: `.pfx`, `.key`, private-key `.pem` | implemented | `FileExclusionTests.Case29_key_text_file_lines_keep_prefixes_and_become_excluded_file_placeholders`<br>`FileExclusionTests.Case29_redact_mode_applies_the_same_exclusion_and_keeps_the_shape`<br>`FileExclusionTests.Case29_binary_pfx_in_the_diff_is_listed_as_excluded`<br>`FileExclusionTests.Case29_negative_cleared_pem_without_private_key_and_ordinary_files_are_not_excluded`<br>`FileExclusionTests.B2_a_pem_or_crt_diff_without_a_visible_begin_marker_is_excluded_by_default`<br>`FileExclusionTests.B2_a_cleared_crt_is_not_excluded`<br>`FileExclusionTests.B2_a_cleared_path_with_a_begin_marker_in_the_hunk_is_still_excluded`<br>`FileExclusionTests.B2_a_renamed_pem_is_cleared_only_when_both_paths_are_cleared` |
| 30 | P: line count and line endings preserved | implemented | `InvariantTests.Case30_line_count_and_line_endings_are_preserved_for_any_input`<br>`InvariantTests.Case30_line_count_and_line_endings_are_preserved_for_any_diff` |
| 31 | P: idempotence | implemented | `InvariantTests.Case31_redaction_is_idempotent`<br>`InvariantTests.Case31_committed_failing_seeds_are_idempotent` |
| 32 | P: diff prefixes and `@@` ranges unchanged | implemented | `InvariantTests.Case32_diff_prefixes_hunk_ranges_hunkrefs_and_fingerprint_are_unchanged` |
| 33 | Stable ids across carriers and files; key-dependent | gap-filled | `InvariantTests.Case33_same_value_gets_the_same_id_across_diff_file_content_and_files`<br>`InvariantTests.Case33_id_is_the_first_8_hex_of_hmac_sha256_over_the_utf8_value`<br>`PrivateKeyGapTests.Case33_a_private_key_block_has_the_same_id_in_the_diff_in_head_content_and_in_another_file` |
| 34 | Placeholder grammar; triggers no detector | implemented | `InvariantTests.Case34_placeholders_match_the_grammar_are_carrier_safe_and_trigger_no_detector`<br>`PlaceholderTests.B3a_a_placeholder_of_each_category_is_recognised_and_kept` |
| 35 | Overlapping matches: one placeholder, higher severity | pending-WI-R2 | none (WI-R3b) |
| 36 | P (fuzz): never throws, in budget, `UNSCANNABLE` | implemented | `InvariantTests.Case36_random_and_adversarial_input_never_throws_and_finishes_in_budget`<br>`InvariantTests.Case36_over_length_line_is_unscannable_and_keeps_the_diff_prefix` |
| 37 | Fail closed: no request, cache or debug file | skipped-WI-09 | `PipelineCanaryTests.Case37_a_redactor_that_throws_means_no_request_cache_or_debug_file` |
| 38 | End-to-end canary | skipped-WI-09 | `PipelineCanaryTests.Case38_no_planted_value_reaches_any_sink_end_to_end`<br>`PipelineCanaryTests.Case38_fixture_plants_one_value_per_implemented_category_on_both_sides`<br>`PipelineCanaryTests.Case38_redacted_fixture_holds_no_planted_value_in_any_encoding`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change`<br>`PipelineCanaryTests.Scanner_finds_a_planted_value_in_every_encoding_it_claims`<br>`PipelineCanaryTests.Scanner_finds_a_json_escaped_value_that_a_plain_utf8_search_misses`<br>`PipelineCanaryTests.Scanner_reports_nothing_for_clean_bytes_and_never_quotes_the_value` |
| 39 | Credential canary (`GH_TOKEN`, custom headers, redirect) | skipped-WI-08 | `PipelineCanaryTests.Case39_gh_token_in_the_environment_appears_in_no_output`<br>`PipelineCanaryTests.Case39_custom_header_credentials_appear_only_in_the_outbound_request_headers`<br>`PipelineCanaryTests.Case39_redirect_to_a_non_allowlisted_host_is_refused_without_sending_headers` |
| 40 | Architecture: Authoring, LLM surface, `RedactedText`, IVT, BCL-only | implemented | `RedactedTextConstructionTests.Is_declared_in_the_redaction_assembly`<br>`RedactedTextConstructionTests.Is_a_sealed_class_not_a_struct`<br>`RedactedTextConstructionTests.Is_not_a_record`<br>`RedactedTextConstructionTests.Has_no_public_or_protected_constructor`<br>`RedactedTextConstructionTests.Has_no_public_protected_or_init_setter_and_no_visible_field`<br>`RedactedTextConstructionTests.Has_no_conversion_operators`<br>`RedactedTextConstructionTests.Redaction_assembly_grants_internals_only_to_its_test_project`<br>`RedactionBoundaryTests.RedactedText_is_declared_only_in_the_redaction_assembly`<br>`RedactionBoundaryTests.Redaction_assembly_grants_internals_only_to_its_test_project`<br>`RedactionBoundaryTests.Redaction_project_file_grants_internals_only_to_its_test_project`<br>`LlmPublicSurfaceTests.No_public_llm_member_accepts_raw_text`<br>`ReferenceRuleTests.Leak_guards_hold_over_transitive_references`<br>`PurityTests.Project_file_has_no_package_or_assembly_references`<br>`PurityTests.Assembly_references_only_the_bcl` |

## Notes on rows

- Case 38's live tests check the canary fixture and the byte scanner. The end-to-end test stays
  skipped until WI-09. `CanaryFixture.PlantedCategories` covers the WI-R1 categories; WI-R3b adds one
  plant per WI-R2 category.
- Case 40: the Authoring clause is `ReferenceRuleTests.Leak_guards_hold_over_transitive_references`
  with `DependencyRules` forbidding `PrTooling.Store.Evaluation` for `PrTooling.Authoring`. It skips
  until the Authoring project exists (M1).
- Case 28 has a WI-R1 engine test (`EngineTests.Known_public_values_are_recorded_as_info_and_not_redacted`,
  with a test-supplied hash). The case as written needs the WI-R2 known-public wiring and detector
  reachability, so it stays `pending-WI-R2`.

## Mutation table (RA-1) for the WI-R3a tests

Every mutant was applied to a WI-R1 file from an in-memory copy, built with `-warnaserror`, run
against the whole `PrTooling.Redaction.Tests` suite, and then restored. "Killed by" lists every
failing test. For M01 to M19 that is only the new test, so each mutant survives all WI-R1 tests.
A mutant that does not build counts as invalid, never as a kill.

| Id | Case | File | Mutant | Killed by |
|---|---|---|---|---|
| M01 | 2 | Redactor.cs | `Views()`: drop `Flush(baseSide)` at a hunk change (base view crosses hunks) | `PrivateKeyGapTests.Case02_removed_side_key_without_end_marker_stops_at_its_hunk_boundary` |
| M02 | 33 | Redactor.cs | block id over `_lines[j]` (diff prefix included) in place of `Content(j)` | `PrivateKeyGapTests.Case33_a_private_key_block_has_the_same_id_in_the_diff_in_head_content_and_in_another_file` |
| M03 | 4 | Detectors.cs | JWT second segment `{10,}` to `{9,}` (widen) | `DetectorGapTests.Case04_negative_second_segment_of_nine_characters_is_not_a_jwt` |
| M04 | 4 | Detectors.cs | JWT third segment `*` to `+` (narrow) | `DetectorGapTests.Case04_unsigned_jwt_with_an_empty_third_segment_is_redacted` |
| M05 | 5 | Detectors.cs | `gh[pousr]_` to `gh[posr]_` (drop `u`) | `DetectorGapTests.Case05_github_user_to_server_and_refresh_tokens_are_redacted` (u) |
| M06 | 5 | Detectors.cs | `gh[pousr]_` to `gh[pous]_` (drop `r`) | `DetectorGapTests.Case05_github_user_to_server_and_refresh_tokens_are_redacted` (r) |
| M07 | 8 | Detectors.cs | storage key: delete the `^` alternative of the left boundary | `DetectorGapTests.Case08_storage_key_at_the_start_of_a_line_is_redacted` |
| M08 | 14 | Detectors.cs | Entra: delete the `^` alternative of the left boundary | `DetectorGapTests.Case14_entra_secret_at_the_start_of_a_line_is_redacted` |
| M09 | 14 | Detectors.cs | Entra: delete the `$` alternative of the right boundary | `DetectorGapTests.Case14_entra_secret_at_the_end_of_a_line_is_redacted` |
| M10 | 15 | Detectors.cs | `[?&]code=` to `[?]code=` | `DetectorGapTests.Case15_code_after_another_query_parameter_is_redacted` |
| M11 | 15 | Detectors.cs | `code=` detector: delete `ignoreCase: true` | `DetectorGapTests.Case15_code_parameter_is_matched_case_insensitively` |
| M12 | 15 | Detectors.cs | `x-functions-key` detector: delete `ignoreCase: true` | `DetectorGapTests.Case15_functions_key_header_in_canonical_capitalisation_is_redacted` |
| M13 | 15 | Detectors.cs | `x-functions-key` separator `[:=,]` to `[:,]` | `DetectorGapTests.Case15_functions_key_assigned_with_equals_is_redacted` |
| M14 | 19 | Detectors.cs | CRITICAL context: delete `p12` | `DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical` (p12) |
| M15 | 19 | Detectors.cs | CRITICAL context: delete `pkcs12` | `DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical` (pkcs12) |
| M16 | 19 | Detectors.cs | CRITICAL context: delete `privatekey` | `DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical` (privatekey) |
| M17 | 19 | Detectors.cs | CRITICAL context: delete `private_key` | `DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical` (private_key) |
| M18 | 19 | Detectors.cs | line filter: delete `pfx` | `DetectorGapTests.Case19_each_remaining_line_filter_word_enables_the_base64_run_detector` (pfx) |
| M19 | 19 | Detectors.cs | line filter: delete `privatekey` | `DetectorGapTests.Case19_each_remaining_line_filter_word_enables_the_base64_run_detector` (privatekey) |
| M20 | 19 | Detectors.cs | line filter: delete `certificate` | survives: equivalent, because any line containing `certificate` also contains `cert` |
| M21 | 38 | CanaryFixture.cs | scanner: JSON-escaped form replaced by plain UTF-8 | `PipelineCanaryTests.Scanner_finds_a_json_escaped_value_that_a_plain_utf8_search_misses`, `PipelineCanaryTests.Scanner_finds_a_planted_value_in_every_encoding_it_claims` |
| M22 | 38 | CanaryFixture.cs | scanner: drop UTF-16LE | `PipelineCanaryTests.Scanner_finds_a_planted_value_in_every_encoding_it_claims` |
| M23 | 38 | CanaryFixture.cs | scanner: drop URL-encoded | `PipelineCanaryTests.Scanner_finds_a_planted_value_in_every_encoding_it_claims` |
| T01 | all | TRACEABILITY.md | delete the row for case 17 | `TraceabilityTests.Every_section_8_case_has_exactly_one_row_and_every_row_is_a_case` |
| T02 | all | TRACEABILITY.md | rename a WI-R1 test reference (this project) | `TraceabilityTests.Every_test_reference_resolves_to_a_test_method` |
| T03 | 40 | TRACEABILITY.md | rename an architecture-test reference (other project) | `TraceabilityTests.Every_test_reference_resolves_to_a_test_method` |
| T04 | 18 | TRACEABILITY.md | reclassify WI-R2 case 18 as implemented | `TraceabilityTests.Pending_rows_are_exactly_the_wi_r2_cases_and_list_no_tests` |
| T05 | 2 | TRACEABILITY.md | mark a row that lists a Spec/ test as implemented | `TraceabilityTests.Status_matches_where_the_tests_live_and_whether_they_are_skipped` |
| T06 | 4 | TRACEABILITY.md | drop a Spec/ test from its row | `TraceabilityTests.Every_spec_test_is_listed_in_a_row` |
| T07 | 37 | PipelineCanaryTests.cs | un-skip case 37 without wiring it | `PipelineCanaryTests.Case37_a_redactor_that_throws_means_no_request_cache_or_debug_file`, `TraceabilityTests.Status_matches_where_the_tests_live_and_whether_they_are_skipped` |
| T08 | all | TraceabilityTests.cs | parser ignores an unrecognised row (fail open) | `TraceabilityTests.Parser_refuses_an_unrecognised_line` |
| T09 | all | TraceabilityTests.cs | §8 case parser reads past the next heading | `TraceabilityTests.Case_parser_reads_only_section_8` |
| T10 | 37 | TRACEABILITY.md | the row names WI-08 while the test skips for WI-09 | `TraceabilityTests.Status_matches_where_the_tests_live_and_whether_they_are_skipped` |

Invalid and not counted: a fixture mutant that guarded the removed-side plant with an always-false
condition did not build under `-warnaserror`.

Not claimed (residuals, recorded rather than tested): the upper bounds `{36,255}` (GitHub) and
`{31,34}` (Entra), combined with the trailing boundary, leave an over-long token unredacted. Tests
that pin this fail-open behaviour would freeze it, so the bounds are raised with Faramir as a WI-R2
policy question and are not asserted here.
