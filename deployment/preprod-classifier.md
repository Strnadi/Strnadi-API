# Tenant preprod classification

The mobile client can discover `recording-part-analysis` in `/v1/.well-known/capabilities` and request
`GET /v1/recordings/part/{partId}/analysis` anonymously. A missing part or a deleted parent recording returns 404. The response uses offsets in seconds relative to this audio
part. Existing filtered-part endpoints continue to return absolute timestamps and the dialect used by older clients.

A 200 response contains `segments` in classifier order. `representantId` indexes that array, with -1 for
no representative. Each segment carries its interval, source, label, ending, confidence, per-label
probabilities, representative flag, elements, sequence, label inferred from elements, agreement,
embedding and optional map coordinates when supplied. Top-level fields include recording duration,
model metadata, scan counts, elements and the optional frame-by-frame tag track. ONNX confidence and
probabilities use the range 0–1. Missing optional outputs are null. A successful negative result has
an empty segment array. HTTP 204 means a detailed response has yet to be stored, including historical
parts for which only filtered intervals or human decisions exist.

## Spectrograms

- `GET /v1/recordings/filtered/{fpId}/spectrogram` is public. Pass the filtered part's ID.
  The PNG spans its start and end times. The confirmed dialect takes precedence over the predicted
  dialect. The effective label must be marked as a dialect in the catalog. A user guess alone,
  an empty interval or an interval without a unique source audio part returns 404.
  The capability is `filtered-recording-part-spectrogram`.
- `GET /v1/recordings/part/{partId}/spectrogram` returns the full original part. It requires a bearer
  token with the recording review permission and also works for parts awaiting analysis.
  Anonymous requests receive 401. Authenticated users without the permission receive 403.
  The capability is `recording-part-spectrogram`.

Both endpoints render a 1800 × 360 PNG on demand with a linear frequency scale from 0 to 12 kHz.
Missing parts, deleted recordings and unavailable source audio return 404.

## Preprod rollout

On the Strnadi host the locally built image `strnadi-bulk-classifier:9a1be79-accfb977-4686cc76`
contains the classifier and detector. The dedicated preprod Compose project runs that image in a
separate container on `strnadi-api-db-preprod`. It publishes no host port.

1. Run the following from this checkout on the preprod host.

   ```sh
   docker compose -f deployment/preprod-classifier.compose.yaml up -d --wait
   ```

2. Set `Classification__BaseUrl=http://preprod-classifier:8000/` in the preprod Tenant
   runtime configuration (Infisical, preprod, `/tenant`). Set `Classification__IncludeTags=true` if
   mobile needs the larger continuous probability track. Segment-level elements and embeddings use
   the default request. Check API-to-classifier connectivity from the preprod network.
3. Promote this change through the Tenant preprod deployment for `rewrite`. Its EF bundle adds
   `recording_part_analyses`, keyed by the original part ID. Existing review rows, IDs and file paths
   are preserved. New uploads store the model response and the legacy filtered segments in one transaction.
4. Classify a short preprod upload. Check the detail endpoint without a token and verify the filtered
   segment timestamps and dialect through the existing endpoint.

## Historical parts

Run the maintenance command in the newly deployed preprod API container. By default it only checks
eligibility and whether the stored audio exists.

```sh
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications --apply --part PART_ID
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications --apply
```

The selection covers every part whose parent recording is visible, including parts with
admin-confirmed dialects. The default skips existing model results. Pass `--refresh` to
re-evaluate them too. To apply a staged run, add `--from-results DIRECTORY`. The loader
requires one `{partId}.json` per readable part containing `id`, the SHA-256 of the input
audio as `sha256`, and the classifier response as `analysis`. It validates the ID, audio
hash and ONNX response before writing the machine result. Failures are logged by part ID
and set a nonzero exit status. Missing audio is counted separately.

For legacy audio, the resolver uses the stored path or an exact recording-ID/part-ID
filename in the configured recording directories. Normalized WAVs are preferred for
fallback, followed by plain and original WAVs. The same resolver serves spectrograms.

The part analysis endpoint also returns `adminReviews` for current confirmed intervals.
A model song qualifies for comparison when at least half its duration overlaps the human
interval. A matching dialect contributes only syllables wholly inside both intervals.
A competing human label or a second audio part overlapping a syllable makes its attribution ambiguous.
Non-dialect categories and a contradictory dialect inferred from the elements do not contribute syllables. Each result
identifies the filtered part and model segment. Conflicts, insufficient overlap, absent
detections and zero-duration annotations can be reviewed separately. Raw ONNX output
is preserved alongside this view. The maintenance command only updates machine analysis
and preserves existing review rows and the upload projection flag.
