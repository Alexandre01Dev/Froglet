#!/bin/bash
# Keep a missing shared store from silently selecting the local SQLite or file defaults.
set -euo pipefail
umask 077
case ${FROGPKG_DB:-} in
  postgres://?*|postgresql://?*|Host=?*) ;;
  *) echo 'A PostgreSQL database is required.' >&2; exit 64 ;;
esac
case ${FROGPKG_BLOBS:-} in
  s3://?*\?endpoint=https://?*) ;;
  *) echo 'An S3 bucket with an HTTPS endpoint is required.' >&2; exit 64 ;;
esac
if [[ -z ${FROGPKG_S3_ACCESS_KEY_ID:-} || -z ${FROGPKG_S3_SECRET_ACCESS_KEY:-} ]]; then
  echo 'Missing S3 configuration.' >&2
  exit 64
fi
if [[ ${1:-} == --check ]]; then exit 0; fi
exec dotnet /app/frogpkg.dll serve
