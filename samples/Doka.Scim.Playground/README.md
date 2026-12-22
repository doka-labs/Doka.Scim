# Doka.Scim playground

A ready Doka.Scim server for trying it with your own SCIM tester or client. It
runs the [MariaDB reference host](../Doka.Scim.ReferenceHost/README.md) with a
fresh MariaDB database, a private CA and a test token. Docker is the only
requirement; the host, its database schema and the test material are built
and created in containers.

**Demo only.** Use synthetic data. The CA, the keys and the token are
generated for this machine and are not meant for production. The host listens
on `127.0.0.1` only.

## Three steps

1. Start the playground from this directory (the first build takes a few
   minutes):

   ```sh
   docker compose up --build
   ```

   When the host is ready, the `ready` service prints the base URL and the
   token. Keep the command running; Ctrl+C stops the playground.

2. Take the connection details from the `output` folder of this directory:

   - `ca.crt`: the CA that issued the host certificate; trust it in your tester
   - `token`: the bearer token
   - `scim.env`: `SCIM_BASE_URL` and `SCIM_AUTH_TOKEN` as environment variables

   The base URL is `https://localhost:8443/scim/v2`. A quick check:

   ```sh
   curl --cacert output/ca.crt -H "Authorization: Bearer $(cat output/token)" \
     https://localhost:8443/scim/v2/Users
   ```

3. Point your tester at it. For example
   [scim-validator](https://github.com/scimsandbox/scim-validator), in its own
   checkout with Java and Maven, where `PLAYGROUND` is the path of this
   directory:

   ```sh
   keytool -importcert -noprompt -alias doka-scim-playground -file "$PLAYGROUND/output/ca.crt" \
     -storetype PKCS12 -keystore playground-ca.p12 -storepass playground
   set -a; . "$PLAYGROUND/output/scim.env"; set +a
   SCIM_TESTCONTAINERS_ENABLED=false \
   JAVA_TOOL_OPTIONS="-Djavax.net.ssl.trustStore=$PWD/playground-ca.p12 -Djavax.net.ssl.trustStoreType=PKCS12 -Djavax.net.ssl.trustStorePassword=playground" \
     mvn test -Dtest=ScimValidatorSuiteRunner -Dsurefire.failIfNoSpecifiedTests=false
   ```

   Other testers need the same three things: the base URL, the bearer token
   and trust in `ca.crt`.

## What the playground offers

The token's client has every operation (Read, Search, Create, Replace, Patch,
Delete) and every field of these resources:

- Users with the core schema, the Enterprise User extension and the example
  Assignment extension of the reference host
- Groups with members
- Filtering, sorting, paging, `attributes` and `excludedAttributes`, POST
  `.search`, PATCH, Bulk and the discovery endpoints
  (`/ServiceProviderConfig`, `/Schemas`, `/ResourceTypes`)

Not included: asynchronous requests and Security Event Tokens, which the
reference host does not enable, and `/Me`, which answers 501 because the host
maps service identities, not end users.

## Settings and limits

| Setting | Value | Change with |
|---|---|---|
| Port on 127.0.0.1 | 8443 | `PLAYGROUND_PORT` |
| Token lifetime | 12 hours, a new token on every start | `PLAYGROUND_TOKEN_HOURS` |
| CA and certificate lifetime | 90 days from the first start | `PLAYGROUND_CERTIFICATE_DAYS` |
| Search rate per client and in total | 1000 searches at once, 1000 more per second | `SEARCH_RATE` in [fixture.py](../../docker/conformance/fixture.py) |
| Concurrent requests | 32; more answer 503 | provider default |
| Bulk | 1000 operations, 10 MiB per request | provider default |

The search rate is set so that a full tester run gets no 429. Set the
variables in the environment of `docker compose up`, for example
`PLAYGROUND_PORT=9443 docker compose up --build`.

## Restart and reset

`docker compose up` again keeps the database, the CA and the certificates and
issues a new token. To remove everything, including the database and every
key:

```sh
docker compose down --volumes
```

The next start creates a new CA, so trust the new `output/ca.crt` again.

## How it is built

[compose.yml](compose.yml) extends the services of the
[conformance run](../../docker/conformance/compose.yml): the reference host
image, MariaDB with the host's migration script, the test issuer and the
readiness gate. [playground.py](playground.py) uses the conformance fixture to
create the material once, writes the host settings for the published port on
every start and copies the CA and the token to `output`. The database and the
issuer are reachable only inside the compose network.
