# Worker Service

ASP.NET Core Worker Service for metric collection, file scanning, and alert generation.

## Notes

- Provides the collector structure, config, DB writer, alert builder, and file scan service.
- Current metric collection is local-first and can be extended further for richer Windows counters and remote PowerShell collection.
