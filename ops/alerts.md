# Recommended Grafana alerts

Metrics are exported over OTLP to Grafana Cloud (see `OTEL_*` in `docker-compose.yml`). Grafana Cloud
converts OTel names to Prometheus ones: dots become underscores, and the unit is added as a suffix
(`_seconds`, `_bytes`, `_total`). Check the exact names in Explore before saving an alert, and add
`service_name="<OTEL_SERVICE_NAME>"` if several services report to the same stack.

Thresholds are starting points for a small user base. Tune them once there is a few weeks of baseline.

## Where the metrics come from

| Metric (Prometheus name) | Source | Used for |
| --- | --- | --- |
| `http_server_request_duration_seconds_count` | Built-in `Microsoft.AspNetCore.Hosting` meter. Labels: `http_response_status_code`, `http_route` | 413, 429, 507 and 5xx counts per route |
| `aspnetcore_rate_limiting_requests_total` | Built-in `Microsoft.AspNetCore.RateLimiting` meter. Label: `aspnetcore_rate_limiting_result` (`acquired`, `global_limiter`, `endpoint_limiter`, `request_canceled`) | Which limiter rejected requests |
| `amber_sync_storage_used_bytes` | `SyncStorageMetricsJob` (meter `Amber.Sync`), refreshed every 10 minutes | Total bytes stored across all users |

## Abuse

### Rate limiting spike
Many 429s usually mean one client is hammering the API, or the limits are too tight for real use.

```promql
sum(rate(aspnetcore_rate_limiting_requests_total{aspnetcore_rate_limiting_result=~"global_limiter|endpoint_limiter"}[5m])) * 60
```
Alert when the value is **> 30 rejections/min for 10m**. Severity: warning.

Auth endpoints use their own stricter policy, so rejections there suggest credential stuffing:

```promql
sum(rate(http_server_request_duration_seconds_count{http_response_status_code="429", http_route=~".*auth.*"}[5m])) * 60
```
Alert when the value is **> 10/min for 5m**. Severity: warning.

### Oversized sync pushes (413)
Sync clients split their batches, so a 413 means a buggy client or someone probing the size limit.

```promql
sum(increase(http_server_request_duration_seconds_count{http_response_status_code="413"}[15m]))
```
Alert when the value is **> 5 in 15m**. Severity: warning.

## Storage

### Users hitting the storage quota (507)
```promql
sum(increase(http_server_request_duration_seconds_count{http_response_status_code="507"}[1h]))
```
Alert when the value is **> 20 in 1h**. Severity: info. Either one client is retrying a push that can never fit, or
`SyncConfigurations:MaxSyncCellsStoragePerUserInBytes` needs revisiting.

### Total stored bytes
Size this to the database volume. For example, warn at 70% of a 50 GB disk:

```promql
max(amber_sync_storage_used_bytes)
```
Alert when the value is **> 35e9**. Severity: warning. Raise it to critical at 85%.

Fast growth catches abuse before the disk fills up:

```promql
delta(max(amber_sync_storage_used_bytes)[1h:5m])
```
Alert when the value is **> 1e9 (1 GB/hour)**. Severity: warning.

### Storage metric stale
The gauge stops reporting if the app is down, or once the refresh query has failed for 20 minutes (twice the
refresh interval). Failures are logged as
`Failed to refresh the total stored bytes metric.`

```promql
absent_over_time(amber_sync_storage_used_bytes[30m])
```
Severity: warning.

## Health

### 5xx error rate
```promql
sum(rate(http_server_request_duration_seconds_count{http_response_status_code=~"5.."}[5m]))
  / sum(rate(http_server_request_duration_seconds_count[5m]))
```
Alert when the value is **> 2% for 10m**. Severity: critical.

## Not covered yet

- **Blob commits and failures, download-cap hits**: add them with the blob storage work.
- **Background job results** (`InactiveUserCleanupJob` and future jobs): add a success/failure counter per job.
  Until then, alert on the `An error occured during daily deletion of inactive users` log line in Loki.
