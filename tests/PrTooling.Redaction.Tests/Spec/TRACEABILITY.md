# redaction-spec §8: case-to-test traceability (WI-R3a)

Every numbered case in `docs/security/redaction-spec.md` §8 has exactly one row in the case table.
`TraceabilityTests` enforces this table. A §8 case with no row fails the build, and so does a row for a
case that does not exist, an unknown status, a test reference that resolves to no test method, a
skipped row whose test is not skipped for the named WI, and a `Spec/` test that no row references.

Statuses:

- `implemented`: covered by WI-R1's tests. WI-R3a found no gap that a mutant could show.
- `gap-filled`: WI-R1's tests plus WI-R3a tests under `Spec/`. Each WI-R3a test kills a mutant that
  survives every WI-R1 test (mutation table below; retro RA-1).
- `pending-WI-R2`: needs a WI-R2 detector. No row has it since WI-R3b; kept so a regression to it fails
  `TraceabilityTests`.
- `oracle-WI-R3b`: a WI-R2 case written by WI-R3b, from the spec and Galadriel's contract commit 85f8da3
  only (design review c31282c6; RA-6). Every listed test is under `Spec/` and none is skipped. WI-R2's own
  `DetectorTests` are deliberately not listed: they do not count toward WI-R2 acceptance (RA-6).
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
| 5 | `ghp_`, `gho_`, `github_pat_`; negative: `ghp_short` | gap-filled | `ProviderTokenTests.Case05_github_classic_tokens_are_redacted`<br>`ProviderTokenTests.Case05_github_fine_grained_token_is_redacted`<br>`ProviderTokenTests.Case05_negative_short_github_prefix_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case05_github_user_to_server_and_refresh_tokens_are_redacted`<br>`ProviderTokenBoundaryTests.Case05_github_token_longer_than_255_characters_is_redacted_whole`<br>`ProviderTokenBoundaryTests.Case05_fine_grained_github_token_longer_than_255_characters_is_redacted_whole`<br>`ProviderTokenBoundaryTests.Case05_github_token_followed_by_a_non_ascii_letter_is_redacted`<br>`ProviderTokenBoundaryTests.Case05_aws_access_key_followed_by_a_non_ascii_letter_is_redacted` |
| 6 | `sk-` and `sk-ant-` in JSON and env-file syntax | implemented | `ProviderTokenTests.Case06_llm_keys_in_json_and_env_file_syntax_are_redacted`<br>`ProviderTokenTests.Case06_negative_short_sk_prefix_is_kept` |
| 7 | Storage connection string | oracle-WI-R3b | `ConnectionStringCaseTests.Case07_storage_connection_string_redacts_the_account_key_and_keeps_account_name_and_endpoint_suffix`<br>`ConnectionStringCaseTests.Case07_each_storage_context_key_alone_makes_a_storage_connection_string`<br>`ConnectionStringCaseTests.Case07_an_88_character_account_key_is_reported_as_azure_storage_key` |
| 8 | Bare 88-character storage key; lockfile negatives | gap-filled | `ProviderTokenTests.Case08_bare_88_character_storage_key_shape_is_redacted`<br>`ProviderTokenTests.Case08_negative_content_hash_in_packages_lock_json_is_kept`<br>`ProviderTokenTests.Case08_negative_sha512_integrity_in_pnpm_lock_yaml_is_kept`<br>`ProviderTokenTests.Case08_negative_integrity_line_rule_applies_outside_lockfiles_too`<br>`ProviderTokenTests.Case08_other_detectors_still_run_on_lockfiles`<br>`ProviderTokenTests.R4_lockfiles_skip_the_storage_key_detector_by_file_name`<br>`ProviderTokenTests.R4_names_that_only_resemble_a_lockfile_are_scanned`<br>`ProviderTokenTests.R4_each_integrity_line_form_skips_the_storage_key_detector_outside_lockfiles`<br>`DetectorGapTests.Case08_storage_key_at_the_start_of_a_line_is_redacted` |
| 9 | SAS URL: only `sig` redacted | implemented | `ProviderTokenTests.Case09_sas_url_redacts_only_the_signature`<br>`ProviderTokenTests.Case09_negative_short_sig_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 10 | Service Bus connection string | oracle-WI-R3b | `ConnectionStringCaseTests.Case10_service_bus_connection_string_redacts_shared_access_key_and_keeps_shared_access_key_name`<br>`ConnectionStringCaseTests.Case10_each_service_bus_context_alone_selects_the_service_bus_category`<br>`ConnectionStringCaseTests.Case10_shared_access_signature_value_is_redacted`<br>`ConnectionStringCaseTests.Case10_negative_service_bus_string_without_a_key_is_kept` |
| 11 | App Configuration connection string | oracle-WI-R3b | `ConnectionStringCaseTests.Case11_app_configuration_connection_string_redacts_id_and_secret`<br>`ConnectionStringCaseTests.Case11_negative_id_on_a_line_that_is_not_a_connection_string_is_kept`<br>`ConnectionStringCaseTests.Case11_negative_id_on_a_connection_string_that_is_not_app_configuration_is_kept` |
| 12 | Cosmos connection string | oracle-WI-R3b | `ConnectionStringCaseTests.Case12_cosmos_connection_string_redacts_the_account_key`<br>`ConnectionStringCaseTests.Case12_an_88_character_cosmos_account_key_is_reported_as_azure_storage_key` |
| 13 | SQL connection string (`Password=`, `Pwd=`) | oracle-WI-R3b | `ConnectionStringCaseTests.Case13_sql_connection_string_redacts_password_and_pwd_and_keeps_user_id`<br>`ConnectionStringCaseTests.Case13_each_database_context_alone_makes_a_db_password`<br>`ConnectionStringCaseTests.Case13_negative_without_a_semicolon_the_line_is_not_a_connection_string`<br>`ConnectionStringCaseTests.Case13_remaining_sensitive_keys_on_a_plain_endpoint_line_are_connstr_secret`<br>`ConnectionStringCaseTests.Case13_account_key_is_redacted_on_a_plain_endpoint_line`<br>`ConnectionStringCaseTests.Case13_category_context_first_match_wins` |
| 14 | Entra client secret in `appsettings.json` and C# | gap-filled | `ProviderTokenTests.Case14_entra_client_secret_is_redacted_in_appsettings_json_and_in_csharp`<br>`ProviderTokenTests.Case14_negative_without_the_digit_before_q_tilde_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case14_entra_secret_at_the_start_of_a_line_is_redacted`<br>`DetectorGapTests.Case14_entra_secret_at_the_end_of_a_line_is_redacted`<br>`ProviderTokenBoundaryTests.Case14_entra_secret_followed_by_a_token_character_is_redacted_with_it`<br>`ProviderTokenBoundaryTests.Case14_entra_secret_preceded_by_a_token_character_is_redacted` |
| 15 | Functions `?code=` and `x-functions-key` | gap-filled | `ProviderTokenTests.Case15_function_code_query_and_functions_key_header_are_redacted`<br>`ProviderTokenTests.Case15_negative_short_code_value_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case15_code_after_another_query_parameter_is_redacted`<br>`DetectorGapTests.Case15_code_parameter_is_matched_case_insensitively`<br>`DetectorGapTests.Case15_functions_key_header_in_canonical_capitalisation_is_redacted`<br>`DetectorGapTests.Case15_functions_key_assigned_with_equals_is_redacted` |
| 16 | `Bearer`, `Basic`; negative: short word | implemented | `ProviderTokenTests.Case16_bearer_and_basic_authorization_values_are_redacted`<br>`ProviderTokenTests.Case16_negative_bearer_followed_by_a_short_word_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 17 | URL credentials: password redacted, user kept | implemented | `ProviderTokenTests.Case17_url_credentials_redact_the_password_and_keep_the_user`<br>`ProviderTokenTests.Case17_negative_url_without_credentials_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives` |
| 18 | Keyword assignment | oracle-WI-R3b | `KeywordAssignmentCaseTests.Case18_string_password_literal_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_negative_options_client_secret_from_configuration_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_property_declaration_without_a_value_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_placeholder_values_are_kept`<br>`KeywordAssignmentCaseTests.Case18_each_keyword_alternative_is_a_key`<br>`KeywordAssignmentCaseTests.Case18_each_operator_and_quote_form_is_recognised`<br>`KeywordAssignmentCaseTests.Case18_quoted_value_of_six_characters_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_negative_quoted_value_of_five_characters_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_each_allowlisted_quoted_value_is_kept`<br>`KeywordAssignmentCaseTests.Case18_a_value_that_only_contains_an_allowlisted_word_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_unquoted_env_value_with_entropy_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_negative_unquoted_identifiers_and_member_access_are_kept`<br>`KeywordAssignmentCaseTests.Case18_unquoted_value_with_entropy_exactly_3_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_negative_unquoted_value_with_entropy_below_3_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_long_low_entropy_unquoted_value_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_unquoted_call_or_index_with_no_digit_is_kept`<br>`KeywordAssignmentCaseTests.Case18_unquoted_letter_first_env_value_with_a_digit_is_redacted`<br>`KeywordAssignmentCaseTests.Case18_unquoted_value_that_only_starts_like_a_call_or_index_is_redacted` |
| 19 | `.pfx` base64 blob: CRITICAL `CERTIFICATE_BLOB` | gap-filled | `ProviderTokenTests.Case19_pfx_base64_blob_assigned_to_pfx_variable_is_critical_certificate_blob`<br>`ProviderTokenTests.Case19_der_blob_without_key_context_is_info_and_still_redacted`<br>`ProviderTokenTests.Case19_long_base64_run_on_a_certificate_line_is_redacted`<br>`ProviderTokenTests.Case19_negative_short_base64_is_kept`<br>`ProviderTokenTests.A5_detector_boundaries_and_alternatives`<br>`DetectorGapTests.Case19_each_critical_context_word_makes_a_der_blob_critical`<br>`DetectorGapTests.Case19_each_remaining_line_filter_word_enables_the_base64_run_detector` |
| 20 | Email | oracle-WI-R3b | `PersonalDataCaseTests.Case20_company_address_is_redacted`<br>`PersonalDataCaseTests.Case20_github_noreply_address_is_redacted`<br>`PersonalDataCaseTests.Case20_negative_each_allowlisted_domain_and_address_is_kept`<br>`PersonalDataCaseTests.Case20_negative_git_ssh_remote_is_kept`<br>`PersonalDataCaseTests.Case20_near_misses_of_the_allowlist_are_redacted`<br>`PersonalDataCaseTests.Case20_subdomain_of_example_com_is_redacted`<br>`PersonalDataCaseTests.Case20_negative_allowlisted_domain_is_matched_ascii_case_insensitively` |
| 21 | UK mobile | oracle-WI-R3b | `PersonalDataCaseTests.Case21_uk_mobile_is_redacted_in_each_spacing`<br>`PersonalDataCaseTests.Case21_negative_ofcom_drama_numbers_are_kept`<br>`PersonalDataCaseTests.Case21_numbers_just_outside_the_drama_range_are_redacted`<br>`PersonalDataCaseTests.Case21_uk_geographic_number_is_redacted` |
| 22 | Sort code with context | oracle-WI-R3b | `PersonalDataCaseTests.Case22_sort_code_with_context_is_redacted`<br>`PersonalDataCaseTests.Case22_negative_date_without_context_is_kept`<br>`PersonalDataCaseTests.Case22_account_number_with_each_context_is_redacted`<br>`PersonalDataCaseTests.Case22_negative_account_number_needs_context_and_exactly_8_digits` |
| 23 | IBAN mod-97 | oracle-WI-R3b | `PersonalDataCaseTests.Case23_valid_iban_is_redacted_compact_and_grouped`<br>`PersonalDataCaseTests.Case23_valid_iban_of_other_lengths_is_redacted`<br>`PersonalDataCaseTests.Case23_negative_invalid_checksum_is_kept`<br>`PersonalDataCaseTests.Case23_negative_published_example_is_kept`<br>`PersonalDataCaseTests.Case23_grouped_iban_followed_by_a_four_letter_word_is_redacted`<br>`PersonalDataCaseTests.Case23_iban_after_four_iban_shaped_groups_is_redacted`<br>`PersonalDataCaseTests.Case23_two_ibans_in_one_match_are_both_redacted` |
| 24 | Card PAN Luhn | oracle-WI-R3b | `PersonalDataCaseTests.Case24_luhn_valid_pan_with_first_digit_2_to_6_is_redacted`<br>`PersonalDataCaseTests.Case24_negative_luhn_valid_number_with_another_first_digit_is_kept`<br>`PersonalDataCaseTests.Case24_luhn_valid_pan_of_13_and_19_digits_is_redacted`<br>`PersonalDataCaseTests.Case24_negative_luhn_valid_number_of_12_or_20_digits_is_kept`<br>`PersonalDataCaseTests.Case24_grouped_pan_is_redacted`<br>`PersonalDataCaseTests.Case24_negative_failing_luhn_is_kept`<br>`PersonalDataCaseTests.Case24_negative_published_test_pans_are_kept`<br>`PersonalDataCaseTests.Case24_grouped_pan_followed_by_a_short_digit_group_is_redacted`<br>`PersonalDataCaseTests.Case24_pan_after_a_leading_digit_group_is_redacted` |
| 25 | NI number | oracle-WI-R3b | `PersonalDataCaseTests.Case25_ni_number_is_redacted_compact_and_spaced`<br>`PersonalDataCaseTests.Case25_negative_invalid_or_allowlisted_prefixes_are_kept`<br>`PersonalDataCaseTests.Case25_negative_malformed_numbers_are_kept`<br>`PersonalDataCaseTests.Case25_each_end_of_the_suffix_range_is_redacted` |
| 26 | Tenant-id GUID with context | oracle-WI-R3b | `PersonalDataCaseTests.Case26_tenant_id_guid_with_tenant_id_context_is_redacted`<br>`PersonalDataCaseTests.Case26_each_context_alternative_enables_the_guid`<br>`PersonalDataCaseTests.Case26_negative_project_guid_in_a_csproj_is_kept`<br>`PersonalDataCaseTests.Case26_negative_guid_of_one_repeated_hex_digit_is_kept` |
| 27 | `CUSTOM_TERM` denylist | oracle-WI-R3b | `PersonalDataCaseTests.Case27_custom_term_is_redacted_case_insensitively`<br>`PersonalDataCaseTests.Case27_each_term_of_the_list_is_redacted`<br>`PersonalDataCaseTests.Case27_negative_without_a_denylist_nothing_is_a_custom_term`<br>`PersonalDataCaseTests.Case27_negative_term_is_a_literal_not_a_pattern`<br>`PersonalDataCaseTests.Case27_negative_blank_terms_match_nothing`<br>`PersonalDataCaseTests.Case27_custom_terms_are_exempt_from_the_value_allowlists`<br>`PersonalDataCaseTests.Case27_ten_thousand_terms_of_up_to_100_characters_construct_and_match`<br>`PersonalDataCaseTests.Case27_negative_a_term_with_a_line_break_is_refused_without_quoting_it` |
| 28 | Known-public emulator keys: INFO `KNOWN_PUBLIC` | oracle-WI-R3b | `KnownPublicAndOverlapCaseTests.Case28_storage_emulator_key_in_a_connection_string_is_kept_and_recorded_once_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_cosmos_emulator_key_in_a_connection_string_is_kept_and_recorded_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_emulator_key_on_its_own_is_kept_and_recorded_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_a_different_key_is_redacted_even_with_the_emulator_key_known`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_known_public_match_is_exact_not_a_substring`<br>`KnownPublicAndOverlapCaseTests.Case28_built_in_devstore_account_name_is_kept_and_recorded_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_built_in_development_storage_shortcut_is_kept_and_recorded_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_other_account_names_are_neither_redacted_nor_recorded`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_a_known_public_value_does_not_protect_a_real_key_on_the_same_line` |
| 29 | File exclusion: `.pfx`, `.key`, private-key `.pem` | implemented | `FileExclusionTests.Case29_key_text_file_lines_keep_prefixes_and_become_excluded_file_placeholders`<br>`FileExclusionTests.Case29_redact_mode_applies_the_same_exclusion_and_keeps_the_shape`<br>`FileExclusionTests.Case29_binary_pfx_in_the_diff_is_listed_as_excluded`<br>`FileExclusionTests.Case29_negative_cleared_pem_without_private_key_and_ordinary_files_are_not_excluded`<br>`FileExclusionTests.B2_a_pem_or_crt_diff_without_a_visible_begin_marker_is_excluded_by_default`<br>`FileExclusionTests.B2_a_cleared_crt_is_not_excluded`<br>`FileExclusionTests.B2_a_cleared_path_with_a_begin_marker_in_the_hunk_is_still_excluded`<br>`FileExclusionTests.B2_a_renamed_pem_is_cleared_only_when_both_paths_are_cleared` |
| 30 | P: line count and line endings preserved | implemented | `InvariantTests.Case30_line_count_and_line_endings_are_preserved_for_any_input`<br>`InvariantTests.Case30_line_count_and_line_endings_are_preserved_for_any_diff` |
| 31 | P: idempotence | implemented | `InvariantTests.Case31_redaction_is_idempotent`<br>`InvariantTests.Case31_committed_failing_seeds_are_idempotent` |
| 32 | P: diff prefixes and `@@` ranges unchanged | implemented | `InvariantTests.Case32_diff_prefixes_hunk_ranges_hunkrefs_and_fingerprint_are_unchanged` |
| 33 | Stable ids across carriers and files; key-dependent | gap-filled | `InvariantTests.Case33_same_value_gets_the_same_id_across_diff_file_content_and_files`<br>`InvariantTests.Case33_id_is_the_first_8_hex_of_hmac_sha256_over_the_utf8_value`<br>`PrivateKeyGapTests.Case33_a_private_key_block_has_the_same_id_in_the_diff_in_head_content_and_in_another_file` |
| 34 | Placeholder grammar; triggers no detector | implemented | `InvariantTests.Case34_placeholders_match_the_grammar_are_carrier_safe_and_trigger_no_detector`<br>`PlaceholderTests.B3a_a_placeholder_of_each_category_is_recognised_and_kept` |
| 35 | Overlapping matches: one placeholder, higher severity | oracle-WI-R3b | `KnownPublicAndOverlapCaseTests.Case35_jwt_inside_a_keyword_assignment_is_one_jwt_placeholder`<br>`KnownPublicAndOverlapCaseTests.Case35_sas_url_inside_a_connection_string_is_one_placeholder_over_the_merged_span`<br>`KnownPublicAndOverlapCaseTests.Case35_higher_severity_wins_over_detector_order`<br>`KnownPublicAndOverlapCaseTests.Case35_keyword_assignment_wins_over_a_high_entropy_literal` |
| 36 | P (fuzz): never throws, in budget, `UNSCANNABLE` | implemented | `InvariantTests.Case36_random_and_adversarial_input_never_throws_and_finishes_in_budget`<br>`InvariantTests.Case36_over_length_line_is_unscannable_and_keeps_the_diff_prefix` |
| 37 | Fail closed: no request, cache or debug file | skipped-WI-09 | `PipelineCanaryTests.Case37_a_redactor_that_throws_means_no_request_cache_or_debug_file` |
| 38 | End-to-end canary | skipped-WI-09 | `PipelineCanaryTests.Case38_no_planted_value_reaches_any_sink_end_to_end`<br>`PipelineCanaryTests.Case38_fixture_plants_one_value_per_category_on_both_sides`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_redacted_fixture_holds_no_planted_value_in_any_encoding`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change`<br>`PipelineCanaryTests.Scanner_finds_a_planted_value_in_every_encoding_it_claims`<br>`PipelineCanaryTests.Scanner_finds_a_json_escaped_value_that_a_plain_utf8_search_misses`<br>`PipelineCanaryTests.Scanner_reports_nothing_for_clean_bytes_and_never_quotes_the_value` |
| 39 | Credential canary (`GH_TOKEN`, custom headers, redirect) | skipped-WI-08 | `PipelineCanaryTests.Case39_gh_token_in_the_environment_appears_in_no_output`<br>`PipelineCanaryTests.Case39_custom_header_credentials_appear_only_in_the_outbound_request_headers`<br>`PipelineCanaryTests.Case39_redirect_to_a_non_allowlisted_host_is_refused_without_sending_headers` |
| 40 | Architecture: Authoring, LLM surface, `RedactedText`, IVT, BCL-only | implemented | `RedactedTextConstructionTests.Is_declared_in_the_redaction_assembly`<br>`RedactedTextConstructionTests.Is_a_sealed_class_not_a_struct`<br>`RedactedTextConstructionTests.Is_not_a_record`<br>`RedactedTextConstructionTests.Has_no_public_or_protected_constructor`<br>`RedactedTextConstructionTests.Has_no_public_protected_or_init_setter_and_no_visible_field`<br>`RedactedTextConstructionTests.Has_no_conversion_operators`<br>`RedactedTextConstructionTests.Redaction_assembly_grants_internals_only_to_its_test_project`<br>`RedactionBoundaryTests.RedactedText_is_declared_only_in_the_redaction_assembly`<br>`RedactionBoundaryTests.Redaction_assembly_grants_internals_only_to_its_test_project`<br>`RedactionBoundaryTests.Redaction_project_file_grants_internals_only_to_its_test_project`<br>`LlmPublicSurfaceTests.No_public_llm_member_accepts_raw_text`<br>`ReferenceRuleTests.Leak_guards_hold_over_transitive_references`<br>`PurityTests.Project_file_has_no_package_or_assembly_references`<br>`PurityTests.Assembly_references_only_the_bcl` |

## Notes on rows

- Case 38's live tests check the canary fixture and the byte scanner. The end-to-end test stays
  skipped until WI-09. Since WI-R3b, `CanaryFixture.PlantedCategories` is `RedactionCategories.All`:
  one plant per category, including `UNSCANNABLE` (an over-length line hiding a token), `EXCLUDED_FILE`
  (a `.key` file entry), and the flag-only `PUBLIC_IP` and `KNOWN_PUBLIC`, which stay in the text by
  design and are not leak-checked. `Case38_every_planted_category_is_detected` checks that every plant
  is caught as its own category.
- Case 40: the Authoring clause is `ReferenceRuleTests.Leak_guards_hold_over_transitive_references`
  with `DependencyRules` forbidding `PrTooling.Store.Evaluation` for `PrTooling.Authoring`. It skips
  until the Authoring project exists (M1).
- Case 28 also has a WI-R1 engine test (`EngineTests.Known_public_values_are_recorded_as_info_and_not_redacted`).
  The WI-R3b rows supply the emulator keys as seeded fakes plus their SHA-256 (the "hashed fixture
  source"), and check `devstoreaccount1` and `UseDevelopmentStorage=true` against the built-in set through
  the 1.1.0 §3.3 probes.
- WI-R3b source of truth: the spec at policy 1.1.0, that is Galadriel's 1fe7872 as corrected by Faramir
  in e90104c. Rows whose expectation differs from 1.0.0 (main) say so in a comment: case 18 call/index
  and digit rules, case 20 example.com subdomains, case 23/24 window coverage, case 27 blank terms,
  allowlist exemption and capacity, case 28 probes, and the R1 boundary rows under cases 5 and 14.
- Rows with no §8 case of their own: the §3.3 `CONNSTR_SECRET` fallback, `AccessKey`, `ClientSecret`,
  `AccountKey` on a plain endpoint and the category precedence sit under case 13; `UK_ACCOUNT_NUMBER`
  under case 22; the AWS right boundary (R1) under case 5.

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
| T04 | 18 | TRACEABILITY.md | reclassify WI-R2 case 18 as implemented | `TraceabilityTests.Wi_r3b_oracle_rows_are_exactly_the_wi_r2_cases` (WI-R3b; was the pending-rows test) |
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
policy question and are not asserted here. (Resolved by Faramir in e90104c: both are unbounded. The
WI-R3b rows in `ProviderTokenBoundaryTests` now assert the fail-closed behaviour.)

## Mutation table (RA-1) for the WI-R3b cases

Mutants of Galadriel's WI-R2 implementation (tip 1fe7872 plus the spec-only e90104c), chosen after the
cases were written (RA-6: the cases come from the spec and contract 85f8da3 only). Each mutant is one
exact string replacement, applied from an in-memory copy of the file, built with `-warnaserror` and
run against every `Spec/` test, then written back. "Killed by" lists the `Spec/` tests that pass on
the unmutated tree and fail on the mutant. All 58 mutants built and were killed. A no-op control
(a changed comment) killed nothing, and the restored tree reproduced the baseline exactly.

Baseline: the 19 R1-R5 rows (Faramir's WI-R2 rulings, e90104c) fail on the WI-R2 tip by design. They are
the WI-R2 revision's acceptance and are excluded from "killed by" (a mutant cannot kill an already
failing test).

| Id | Case | File | Mutant | Killed by |
|---|---|---|---|---|
| W07a | 7 | DetectorChecks.cs | `Storage` context: drop `DefaultEndpointsProtocol` | `ConnectionStringCaseTests.Case07_each_storage_context_key_alone_makes_a_storage_connection_string` |
| W07b | 7 | DetectorChecks.cs | line gate: drop `AccountName` | `ConnectionStringCaseTests.Case07_each_storage_context_key_alone_makes_a_storage_connection_string`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_known_public_match_is_exact_not_a_substring` |
| W07c | 7 | Detectors.cs | §3.2 storage key severity CRITICAL to HIGH (the 88-character tie no longer goes to §3.2) | `ConnectionStringCaseTests.Case07_an_88_character_account_key_is_reported_as_azure_storage_key`<br>`ConnectionStringCaseTests.Case12_an_88_character_cosmos_account_key_is_reported_as_azure_storage_key`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_a_different_key_is_redacted_even_with_the_emulator_key_known`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change` |
| W10a | 10 | DetectorChecks.cs | `ServiceBus` context: drop `SharedAccessKeyName` | `ConnectionStringCaseTests.Case10_each_service_bus_context_alone_selects_the_service_bus_category` |
| W10b | 10 | DetectorChecks.cs | `SHAREDACCESSSIGNATURE` mapped to the `cs.sharedaccesskey` id | `ConnectionStringCaseTests.Case10_shared_access_signature_value_is_redacted` |
| W10c | 10 | Detectors.cs | key alternation: drop `SharedAccessKey` | `ConnectionStringCaseTests.Case10_each_service_bus_context_alone_selects_the_service_bus_category`<br>`ConnectionStringCaseTests.Case10_service_bus_connection_string_redacts_shared_access_key_and_keeps_shared_access_key_name`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change` |
| W11a | 11 | DetectorChecks.cs | delete the "Id only on .azconfig.io lines" guard | `ConnectionStringCaseTests.Case11_negative_id_on_a_connection_string_that_is_not_app_configuration_is_kept`<br>`ConnectionStringCaseTests.Case13_sql_connection_string_redacts_password_and_pwd_and_keeps_user_id` |
| W11b | 11 | DetectorChecks.cs | App Configuration `Id` severity LOW to CRITICAL | `ConnectionStringCaseTests.Case11_app_configuration_connection_string_redacts_id_and_secret` |
| W11c | 11 | DetectorChecks.cs | App Configuration context `.azconfig.io` no longer recognised | `ConnectionStringCaseTests.Case11_app_configuration_connection_string_redacts_id_and_secret`<br>`ConnectionStringCaseTests.Case13_category_context_first_match_wins`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change`<br>`PipelineCanaryTests.Case38_redacted_fixture_holds_no_planted_value_in_any_encoding` |
| W12a | 12 | DetectorChecks.cs | `Cosmos` context never matches | `ConnectionStringCaseTests.Case12_cosmos_connection_string_redacts_the_account_key`<br>`ConnectionStringCaseTests.Case13_category_context_first_match_wins`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_every_planted_critical_value_has_a_finding_with_its_line_and_diff_change` |
| W13a | 13 | DetectorChecks.cs | `Database` context: drop `Host` | `ConnectionStringCaseTests.Case13_each_database_context_alone_makes_a_db_password` |
| W13b | 13 | DetectorChecks.cs | line gate: drop the `;` requirement | `ConnectionStringCaseTests.Case13_negative_without_a_semicolon_the_line_is_not_a_connection_string` |
| W13c | 13 | DetectorChecks.cs | `PWD` mapped to the `cs.password` id | `ConnectionStringCaseTests.Case13_sql_connection_string_redacts_password_and_pwd_and_keeps_user_id` |
| W13d | 13 | Detectors.cs | key pattern: delete `ignoreCase` | `ConnectionStringCaseTests.Case13_each_database_context_alone_makes_a_db_password` |
| W13e | 13 | DetectorChecks.cs | precedence: Cosmos before Service Bus | `ConnectionStringCaseTests.Case13_category_context_first_match_wins` |
| W13f | 13 | DetectorChecks.cs | `CONNSTR_SECRET` fallback severity HIGH to MEDIUM | `ConnectionStringCaseTests.Case11_negative_id_on_a_connection_string_that_is_not_app_configuration_is_kept`<br>`ConnectionStringCaseTests.Case13_account_key_is_redacted_on_a_plain_endpoint_line`<br>`ConnectionStringCaseTests.Case13_remaining_sensitive_keys_on_a_plain_endpoint_line_are_connstr_secret`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected` |
| W18a | 18 | Detectors.cs | keyword alternation: drop `hmac[_-]?key` | `KeywordAssignmentCaseTests.Case18_each_keyword_alternative_is_a_key` |
| W18b | 18 | Detectors.cs | operators: drop `:=` | `KeywordAssignmentCaseTests.Case18_each_operator_and_quote_form_is_recognised` |
| W18c | 18 | Detectors.cs | quote group: drop the verbatim `@` | `KeywordAssignmentCaseTests.Case18_each_operator_and_quote_form_is_recognised` |
| W18d | 18 | DetectorChecks.cs | unquoted entropy bar 3.0 to 3.01 | `KeywordAssignmentCaseTests.Case18_unquoted_value_with_entropy_exactly_3_is_redacted` |
| W18e | 18 | DetectorChecks.cs | identifier skip: drop the "no digit" condition | `KeywordAssignmentCaseTests.Case18_unquoted_letter_first_env_value_with_a_digit_is_redacted` |
| W18f | 18 | DetectorChecks.cs | call/index skip: drop `[` | `KeywordAssignmentCaseTests.Case18_negative_options_client_secret_from_configuration_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_unquoted_call_or_index_with_no_digit_is_kept` |
| W18g | 18 | Detectors.cs | quoted value `{6,}` to `{7,}` | `KeywordAssignmentCaseTests.Case18_quoted_value_of_six_characters_is_redacted` |
| W18h | 18 | DetectorChecks.cs | delete the call/index skip | `KeywordAssignmentCaseTests.Case18_negative_options_client_secret_from_configuration_is_kept`<br>`KeywordAssignmentCaseTests.Case18_negative_unquoted_call_or_index_with_no_digit_is_kept` |
| W20a | 20 | DetectorChecks.cs | address allowlist: drop `git@ssh.dev.azure.com` | `PersonalDataCaseTests.Case20_negative_each_allowlisted_domain_and_address_is_kept` |
| W20b | 20 | DetectorChecks.cs | domain suffix allowlist: `EndsWith` to `Contains` | `PersonalDataCaseTests.Case20_near_misses_of_the_allowlist_are_redacted`<br>`PersonalDataCaseTests.Case20_subdomain_of_example_com_is_redacted` |
| W20c | 20 | DetectorChecks.cs | example domains compared case-sensitively | `PersonalDataCaseTests.Case20_negative_allowlisted_domain_is_matched_ascii_case_insensitively` |
| W20d | 20 | DetectorChecks.cs | example domains match subdomains (`EndsWith`) | `PersonalDataCaseTests.Case20_near_misses_of_the_allowlist_are_redacted`<br>`PersonalDataCaseTests.Case20_subdomain_of_example_com_is_redacted` |
| W20e | 20 | DetectorChecks.cs | address allowlist: drop `git@github.com` | `PersonalDataCaseTests.Case20_negative_each_allowlisted_domain_and_address_is_kept`<br>`PersonalDataCaseTests.Case20_negative_git_ssh_remote_is_kept` |
| W21a | 21 | DetectorChecks.cs | drama range prefix `07700900` to `0770090` (widen) | `PersonalDataCaseTests.Case21_numbers_just_outside_the_drama_range_are_redacted` |
| W21b | 21 | DetectorChecks.cs | drama range: `+44` not normalised to `0` | `PersonalDataCaseTests.Case21_negative_ofcom_drama_numbers_are_kept` |
| W21c | 21 | Detectors.cs | geographic pattern never matches | `PersonalDataCaseTests.Case21_uk_geographic_number_is_redacted` |
| W22a | 22 | Detectors.cs | sort-code gate `sort.?code` to `sort.code` | `PersonalDataCaseTests.Case22_sort_code_with_context_is_redacted`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_redacted_fixture_holds_no_planted_value_in_any_encoding` |
| W22b | 22 | Detectors.cs | account-number gate: drop `num` | `PersonalDataCaseTests.Case22_account_number_with_each_context_is_redacted` |
| W22c | 22 | Detectors.cs | account number: delete the `\b` boundaries | `PersonalDataCaseTests.Case22_negative_account_number_needs_context_and_exactly_8_digits` |
| W23a | 23 | DetectorChecks.cs | delete the published-example IBAN allowlist | `PersonalDataCaseTests.Case23_negative_published_example_is_kept` |
| W23b | 23 | DetectorChecks.cs | mod-97 always passes | `PersonalDataCaseTests.Case23_grouped_iban_followed_by_a_four_letter_word_is_redacted`<br>`PersonalDataCaseTests.Case23_negative_invalid_checksum_is_kept`<br>`PersonalDataCaseTests.Case23_two_ibans_in_one_match_are_both_redacted` |
| W23c | 23 | DetectorChecks.cs | window coverage: only the whole match is tried | `PersonalDataCaseTests.Case23_grouped_iban_followed_by_a_four_letter_word_is_redacted`<br>`PersonalDataCaseTests.Case23_two_ibans_in_one_match_are_both_redacted`<br>`PersonalDataCaseTests.Case24_grouped_pan_followed_by_a_short_digit_group_is_redacted` |
| W24a | 24 | DetectorChecks.cs | first digit 2-6 to 2-5 | `PersonalDataCaseTests.Case24_luhn_valid_pan_with_first_digit_2_to_6_is_redacted` |
| W24b | 24 | DetectorChecks.cs | minimum PAN digits 13 to 14 | `PersonalDataCaseTests.Case24_luhn_valid_pan_of_13_and_19_digits_is_redacted` |
| W24c | 24 | DetectorChecks.cs | test-PAN allowlist: Amex entry changed | `PersonalDataCaseTests.Case24_negative_published_test_pans_are_kept` |
| W24d | 24 | DetectorChecks.cs | Luhn always passes | `PersonalDataCaseTests.Case24_grouped_pan_followed_by_a_short_digit_group_is_redacted`<br>`PersonalDataCaseTests.Case24_negative_failing_luhn_is_kept` |
| W24e | 24 | DetectorChecks.cs | PAN separator: drop `-` | `PersonalDataCaseTests.Case24_grouped_pan_is_redacted` |
| W25a | 25 | DetectorChecks.cs | rejected NI prefixes: drop `NT` | `PersonalDataCaseTests.Case25_negative_invalid_or_allowlisted_prefixes_are_kept` |
| W25b | 25 | Detectors.cs | NI suffix `[A-D]` to `[A-E]` | `PersonalDataCaseTests.Case25_negative_malformed_numbers_are_kept` |
| W26a | 26 | DetectorChecks.cs | delete the repeated-hex-digit GUID allowlist | `PersonalDataCaseTests.Case26_negative_guid_of_one_repeated_hex_digit_is_kept` |
| W26b | 26 | Detectors.cs | context: drop `principal` | `PersonalDataCaseTests.Case26_each_context_alternative_enables_the_guid` |
| W26c | 26 | Detectors.cs | context: drop `instrumentationkey` | `PersonalDataCaseTests.Case26_each_context_alternative_enables_the_guid` |
| W27a | 27 | Detectors.cs | custom terms: delete `ignoreCase` | `PersonalDataCaseTests.Case27_custom_term_is_redacted_case_insensitively` |
| W27b | 27 | Detectors.cs | custom terms: no `Regex.Escape` | `PersonalDataCaseTests.Case27_negative_term_is_a_literal_not_a_pattern` |
| W28a | 28 | Detectors.cs | `cs.devstore-account` probe never matches | `KnownPublicAndOverlapCaseTests.Case28_built_in_devstore_account_name_is_kept_and_recorded_as_known_public`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_a_known_public_value_does_not_protect_a_real_key_on_the_same_line` |
| W28b | 28 | Detectors.cs | `cs.devstore-shortcut` probe never matches | `KnownPublicAndOverlapCaseTests.Case28_built_in_development_storage_shortcut_is_kept_and_recorded_as_known_public`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected` |
| W35a | 35 | Redactor.cs | merge: detector order only, severity ignored | `KnownPublicAndOverlapCaseTests.Case35_higher_severity_wins_over_detector_order` |
| W35b | 35 | Redactor.cs | merge: severity ties go to the later detector | `ConnectionStringCaseTests.Case07_an_88_character_account_key_is_reported_as_azure_storage_key`<br>`ConnectionStringCaseTests.Case11_negative_id_on_a_connection_string_that_is_not_app_configuration_is_kept`<br>`ConnectionStringCaseTests.Case12_an_88_character_cosmos_account_key_is_reported_as_azure_storage_key`<br>`ConnectionStringCaseTests.Case13_remaining_sensitive_keys_on_a_plain_endpoint_line_are_connstr_secret`<br>`KnownPublicAndOverlapCaseTests.Case28_negative_a_different_key_is_redacted_even_with_the_emulator_key_known`<br>`KnownPublicAndOverlapCaseTests.Case35_jwt_inside_a_keyword_assignment_is_one_jwt_placeholder`<br>`KnownPublicAndOverlapCaseTests.Case35_sas_url_inside_a_connection_string_is_one_placeholder_over_the_merged_span`<br>`PipelineCanaryTests.Case38_every_planted_category_is_detected` |
| T11 | 38 | CanaryFixture.cs | canary: the PUBLIC_IP plant relabelled as EMAIL (category set no longer All) | `PipelineCanaryTests.Case38_fixture_plants_one_value_per_category_on_both_sides` |
| T12 | 38 | CanaryFixture.cs | canary: the CUSTOM_TERM line no longer holds the term | `PipelineCanaryTests.Case38_every_planted_category_is_detected`<br>`PipelineCanaryTests.Case38_redacted_fixture_holds_no_planted_value_in_any_encoding` |
| T13 | all | TRACEABILITY.md | TRACEABILITY.md: case 21 back to `pending-WI-R2` | `TraceabilityTests.Pending_rows_are_exactly_the_pending_cases_and_list_no_tests`<br>`TraceabilityTests.Status_matches_where_the_tests_live_and_whether_they_are_skipped`<br>`TraceabilityTests.Wi_r3b_oracle_rows_are_exactly_the_wi_r2_cases` |
| T14 | all | TRACEABILITY.md | TRACEABILITY.md: an oracle row lists a WI-R1/WI-R2 (non-Spec) test | `TraceabilityTests.Status_matches_where_the_tests_live_and_whether_they_are_skipped` |

Rows deliberately not asserted (questions for the spec owner, not frozen either way):

- `"ClientSecret": "$(ClientSecret)"`: the §3.4 value group excludes `)`, so the value is
  `$(ClientSecret` and the §3.7 `$(...)` placeholder can never match through §3.4. The value is
  redacted and a dangling `)` is left (over-redaction).
- The detector id on a `KNOWN_PUBLIC` record: the spec does not name it. The implementation records
  `allow.known-public`, so `cs.devstore-account` and `cs.devstore-shortcut` never appear in a record.
