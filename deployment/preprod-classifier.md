# Tenant preprod classification

The mobile client can discover `recording-part-analysis` in `/v1/.well-known/capabilities` and request
`GET /v1/recordings/part/{partId}/analysis` with its bearer token. The recording owner and callers with
`DownloadRecordings` can read the analysis. The response uses offsets in seconds relative to this audio
part. Existing filtered-part endpoints continue to return absolute timestamps and the dialect used by older clients.

A 200 response contains `segments` in classifier order. `representantId` indexes that array, with -1 for
no representative. Each segment carries its interval, source, label, ending, confidence, per-label
probabilities, representative flag, elements, sequence, label inferred from elements, agreement,
embedding and optional map coordinates when supplied. Top-level fields include recording duration,
model metadata, scan counts, elements and the optional frame-by-frame tag track. ONNX confidence and
probabilities use the range 0–1. Missing optional outputs are null. A successful negative result has
an empty segment array. HTTP 204 means a detailed response has yet to be stored, including historical
parts for which only filtered intervals or human decisions exist.

## Part spectrogram

Clients can discover `recording-part-spectrogram` in the capabilities manifest and request
`GET /v1/recordings/part/{partId}/spectrogram` with the same bearer token as the audio.
The response body is an `image/png` (1800 × 360 pixels) covering the full part from left to right.
The vertical scale is linear from 0 Hz at the bottom to 12 kHz at the top. There are no margins
or embedded axes, so the mobile client can overlay relative segment times directly.
The owner or a caller with `DownloadRecordings` may request it. A missing part, deleted recording
or unavailable audio returns 404. The image is rendered from the WAV on request, including for
historical parts with readable audio, independently of classifier results.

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
4. Classify a short preprod upload. Check the detail endpoint as its owner and verify the filtered
   segment timestamps and dialect through the existing endpoint.

## Historical parts

Run the maintenance command in the newly deployed preprod API container. By default it only checks
eligibility and whether the stored audio exists.

```sh
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications --apply --part PART_ID
docker exec strnadi-api-preprod-api-1 dotnet Tenant.Api.dll backfill-classifications --apply
```

The selection covers non-deleted recordings. Every filtered part must be in state 1 (awaiting review)
or 6 (AI only), and every confirmed dialect ID must be null. A recording with no filtered parts also
qualifies. A manual decision, an inconclusive review, or an unknown state excludes the entire recording.
Eligibility is checked again after inference. Already stored ONNX results are skipped, including
empty detections. Failures are logged by part ID and set a nonzero exit status. Repeating the command
resumes from remaining parts.

Backfill adds a detailed prediction alongside the historical review. The original filtered segments,
user guesses and admin decisions keep their IDs and values. Historic probabilities, elements and
embeddings cannot be reconstructed from the review table. Parts without readable audio remain
available through their existing metadata. For legacy files recorded under
`/app/recordings/{recordingId}/{recordingId}_{partId}[.normalized].wav`, Tenant first checks the
matching path under `Storage:RootPath/Strnadi-rec`, then the recorded location.
