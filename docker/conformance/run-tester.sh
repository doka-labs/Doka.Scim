#!/bin/sh
# Runs one external tester against the reference host and records its outcome for report.py.
#
# Usage: run-tester.sh scim-validator | scim2-tester | scim2-test-suite
#
# The tester's own exit code is recorded in status.json next to its raw results, and this script then exits 0:
# the conformance run is diagnostic, and the report decides from the recorded files whether the run is usable.
# A missing base URL or token stops the script before the tester starts, so no tester can fall back to a
# built-in or self-started server. Results of an earlier run in the same directory are removed first.

set -eu

tool="$1"
results=/results
material=/tester

case "${SCIM_BASE_URL:-}" in
  https://*/scim/v2) ;;
  *)
    echo "run-tester: SCIM_BASE_URL must be the reference host's https://<host>:<port>/scim/v2" >&2
    exit 2
    ;;
esac

if [ ! -s "$material/token" ] || [ ! -s "$material/ca.crt" ] || [ ! -s "$material/run.json" ]; then
  echo "run-tester: the run material of $tool is missing" >&2
  exit 2
fi

find "$results" -mindepth 1 -delete
token="$(cat "$material/token")"
started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
code=0

case "$tool" in
  scim-validator)
    # WHY: The JVM trusts only the run's CA; JAVA_TOOL_OPTIONS reaches the test JVM that Surefire forks.
    keytool -importcert -noprompt -alias conformance-ca -file "$material/ca.crt" -storetype PKCS12 \
      -keystore /tmp/conformance-ca.p12 -storepass conformance >/dev/null
    export JAVA_TOOL_OPTIONS="-Djavax.net.ssl.trustStore=/tmp/conformance-ca.p12 \
-Djavax.net.ssl.trustStoreType=PKCS12 -Djavax.net.ssl.trustStorePassword=conformance"
    export SCIM_AUTH_TOKEN="$token"
    # WHY: Without an explicit target the suite would start its own containers.
    export SCIM_TESTCONTAINERS_ENABLED=false
    cd /validator
    mvn --batch-mode --no-transfer-progress --offline test -Dtest=ScimValidatorSuiteRunner \
      -Dsurefire.failIfNoSpecifiedTests=false >"$results/maven.log" 2>&1 || code=$?
    mkdir -p "$results/junit" "$results/catalog"
    if [ -d target/surefire-reports ]; then
      find target/surefire-reports -name 'TEST-*.xml' -exec cp {} "$results/junit/" \;
    fi
    cp /opt/catalog/* "$results/catalog/"
    version="$VALIDATOR_COMMIT"
    ;;
  scim2-tester)
    export SSL_CERT_FILE="$material/ca.crt"
    export SCIM_CLI_HEADERS="Authorization: Bearer $token"
    scim2 --url "$SCIM_BASE_URL" test --seed 1 --format jsonl >"$results/results.jsonl" \
      2>"$results/scim2.log" || code=$?
    version="$(pip show scim2-tester | sed -n 's/^Version: //p')"
    # WHY: The checker documentation quotes the RFC sections; report.py reads them from these sources.
    mkdir -p "$results/catalog"
    package="$(python -c 'import pathlib, scim2_tester; print(pathlib.Path(scim2_tester.__file__).parent)')"
    cp "$package"/checkers/*.py "$package"/checker.py "$results/catalog/"
    ;;
  scim2-test-suite)
    export SSL_CERT_FILE="$material/ca.crt"
    /opt/suite/compliance.test -test.v -test.count=1 -scim.url="$SCIM_BASE_URL" -scim.token="$token" \
      -scim.report="$results/compliance-report.txt" >"$results/go-test.log" 2>&1 || code=$?
    if [ -s "$results/compliance-report.json" ]; then
      /opt/suite/website -report "$results/compliance-report.json" -out "$results/scim-compliance.html" \
        -template /opt/suite/template.gohtml -version "$(echo "$SUITE_COMMIT" | cut -c1-12)" \
        -commit "$SUITE_COMMIT" >"$results/website.log" 2>&1 || echo "website exit $?" >>"$results/website.log"
    fi
    version="$SUITE_COMMIT"
    ;;
  *)
    echo "run-tester: unknown tester $tool" >&2
    exit 2
    ;;
esac

nonce="$(sed -n 's/.*"nonce": *"\([0-9a-f]*\)".*/\1/p' "$material/run.json")"
finished="$(date -u +%Y-%m-%dT%H:%M:%SZ)"
printf '{"tool": "%s", "version": "%s", "exitCode": %d, "nonce": "%s", "started": "%s", "finished": "%s"}\n' \
  "$tool" "$version" "$code" "$nonce" "$started" "$finished" >"$results/status.json"
echo "run-tester: $tool finished with exit code $code"
